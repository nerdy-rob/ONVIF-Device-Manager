using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Runtime.Serialization;
using System.IO.MemoryMappedFiles;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;
using System.IO;
using utils;

namespace odm.player {
	public interface IMetadataReceiver{
		void ProcessMetadata(IntPtr buffer, int size, bool markerBit, int seqNum);
	}

	public class ActionByRef<TArg> : MarshalByRefObject {
		Action<TArg> action;
		public ActionByRef(Action<TArg> action) {
			this.action = action;
		}
		public void Invoke(TArg arg) {
			action(arg);
		}
		public override object InitializeLifetimeService() {
			//
			// Returning null designates an infinite non-expiring lease.
			// We must ensure that RemotingServices.Disconnect() is called 
			// when it's no longer needed otherwise there will be a memory leak.
			//
			return null;
		}
	}

	public class ActionByRef<TArg1, TArg2> : MarshalByRefObject {
		Action<TArg1, TArg2> action;
		public ActionByRef(Action<TArg1, TArg2> action) {
			this.action = action;
		}
		public void Invoke(TArg1 arg1, TArg2 arg2) {
			action(arg1, arg2);
		}
		public override object InitializeLifetimeService() {
			//
			// Returning null designates an infinite non-expiring lease.
			// We must ensure that RemotingServices.Disconnect() is called 
			// when it's no longer needed otherwise there will be a memory leak.
			//
			return null;
		}
	}

	public enum MetadataDropReason {
		PacketLost,
		TooLarge
	}

	/// <summary>
	/// Joins the RTP packets of an ONVIF metadata stream into complete XML documents.
	/// A document ends at the packet with the RTP marker bit. Documents with a lost packet, or longer
	/// than MaxFrameSize, are discarded. Nothing is delivered until the first marker bit has been seen,
	/// because the player may have joined the stream in the middle of a document.
	/// ProcessMetadata must be called once per RTP packet (see VND.ONVIF.METADATA in live555's MediaSession.cpp).
	/// </summary>
	[Serializable]
	public class MetadataFramer : IMetadataReceiver {
		public const int MaxFrameSize = 4 * 1024 * 1024;

		//true when every packet since the last marker bit has been received and buffered
		bool synchronized = false;
		int expectedSeqNum = 0;
		byte[] frame = new byte[0];
		int frameSize = 0;
		ActionByRef<Stream> callback = null;
		ActionByRef<MetadataDropReason> dropped = null;

		/// <param name="callback">receives each complete document</param>
		/// <param name="dropped">optional, called for each document that is discarded</param>
		public MetadataFramer(Action<Stream> callback, Action<MetadataDropReason> dropped = null) {
			this.callback = new ActionByRef<Stream>(callback);
			if (dropped != null) {
				this.dropped = new ActionByRef<MetadataDropReason>(dropped);
			}
		}

		public void ProcessMetadata(IntPtr buffer, int size, bool markerBit, int seqNum) {
			var packetLost = synchronized && seqNum != expectedSeqNum;
			var oversized = synchronized && !packetLost && size > MaxFrameSize - frameSize;
			//RTP sequence numbers are 16 bits wide
			expectedSeqNum = (seqNum + 1) & 0xFFFF;

			if (packetLost) {
				log.WriteInfo("metadata frame discarded: RTP packet lost");
				NotifyDropped(MetadataDropReason.PacketLost);
			} else if (oversized) {
				log.WriteInfo("metadata frame discarded: too large, or the camera doesn't set the RTP marker bit");
				NotifyDropped(MetadataDropReason.TooLarge);
			}
			if (!synchronized || packetLost || oversized) {
				//skip the rest of this frame, the next one starts after the marker bit
				frameSize = 0;
				synchronized = markerBit;
				return;
			}

			if (frame.Length < frameSize + size) {
				Array.Resize(ref frame, Math.Min(MaxFrameSize, (frameSize + size) * 2));
			}
			Marshal.Copy(buffer, frame, frameSize, size);
			frameSize += size;
			if (!markerBit) {
				return;
			}

			var completeSize = frameSize;
			frameSize = 0;
			if (completeSize == 0) {
				return;
			}
			using (var stream = new MemoryStream(frame, 0, completeSize, false)) {
				try {
					callback.Invoke(stream);
				} catch (Exception err) {
					//swallow error
					log.WriteError(err);
				}
			}
		}

		void NotifyDropped(MetadataDropReason reason) {
			if (dropped == null) {
				return;
			}
			try {
				dropped.Invoke(reason);
			} catch (Exception err) {
				//swallow error
				log.WriteError(err);
			}
		}
	}
}
