using System;
using System.Runtime.InteropServices;
using System.Text;
using odm.player;
using utils;

namespace odm.hosting {

	/// <summary>The C++ player (odm.player.native.dll).</summary>
	static class NativePlayer {
		const string library = "odm.player.native";

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		[return: MarshalAs(UnmanagedType.U1)]
		delegate bool InitializedCallback(IntPtr session);

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		delegate void ShutdownCallback();

		[UnmanagedFunctionPointer(CallingConvention.Cdecl)]
		delegate void MetadataCallback(IntPtr buffer, int size, [MarshalAs(UnmanagedType.U1)] bool markerBit, int seqNum);

		//PlayerOptions in player.cpp has the same fields in the same order
		[StructLayout(LayoutKind.Sequential)]
		struct Options {
			public IntPtr url;
			public IntPtr userName;
			public IntPtr password;
			public int transport;
			public int pixelFormat;
			public int width;
			public int height;
			public int stride;
			public IntPtr scan0;
			public IntPtr signal;
			public IntPtr info;
			public int infoSize;
			public InitializedCallback initialized;
			public ShutdownCallback shutdown;
			public MetadataCallback metadata;
		}

		[DllImport(library, CallingConvention = CallingConvention.Cdecl)]
		static extern int odm_player_play(ref Options options);

		[DllImport(library, CallingConvention = CallingConvention.Cdecl)]
		static extern void odm_player_close(IntPtr session);

		class Session : IPlaybackSession {
			readonly IntPtr session;
			public Session(IntPtr session) {
				this.session = session;
			}
			public void Close() {
				odm_player_close(session);
			}
		}

		/// <summary>Plays a stream, and returns when that has ended.</summary>
		public static void Play(PlayerTask task, IPlaybackController controller, IMetadataReceiver metadataReceiver) {
			var stream = task.mediaStreamInfo;
			var login = stream.userNameToken;
			var options = new Options {
				transport = Transport(stream.transport),
				initialized = session => controller.Initialized(new Session(session)),
				shutdown = controller.Shutdown,
			};
			if (metadataReceiver != null) {
				options.metadata = (buffer, size, markerBit, seqNum) => {
					try {
						metadataReceiver.ProcessMetadata(buffer, size, markerBit, seqNum);
					} catch (Exception err) {
						log.WriteError(err);
					}
				};
			}
			IDisposable<MappedData> picture = null;
			try {
				options.url = Marshal.StringToCoTaskMemUTF8(stream.url);
				if (login != null) {
					options.userName = Marshal.StringToCoTaskMemUTF8(login.userName);
					options.password = Marshal.StringToCoTaskMemUTF8(login.password ?? "");
				}
				var video = task.videoBuffer;
				if (video != null) {
					picture = video.Lock();
					options.pixelFormat = PixelFormat(video.pixelFormat);
					options.width = video.width;
					options.height = video.height;
					options.stride = video.stride;
					options.scan0 = picture.value.scan0Ptr;
					options.signal = picture.value.signalPtr;
					options.info = picture.value.infoPtr;
					options.infoSize = VideoBuffer.INFO_SIZE;
				}
				var result = odm_player_play(ref options);
				if (result != 0) {
					throw new Exception("the player failed, code " + result);
				}
			} finally {
				//the C++ side calls them until it returns
				GC.KeepAlive(options.initialized);
				GC.KeepAlive(options.shutdown);
				GC.KeepAlive(options.metadata);
				if (picture != null) {
					picture.Dispose();
				}
				Marshal.ZeroFreeCoTaskMemUTF8(options.url);
				Marshal.ZeroFreeCoTaskMemUTF8(options.userName);
				Marshal.ZeroFreeCoTaskMemUTF8(options.password);
			}
		}

		static int Transport(MediaStreamInfo.Transport transport) {
			switch (transport) {
				case MediaStreamInfo.Transport.Udp: return 0;
				case MediaStreamInfo.Transport.Tcp: return 1;
				case MediaStreamInfo.Transport.Http: return 2;
				default: throw new Exception("unsupported transport");
			}
		}

		static int PixelFormat(PixFrmt format) {
			if (format == PixFrmt.rgb24) return 0;
			if (format == PixFrmt.bgr24) return 1;
			if (format == PixFrmt.argb32) return 2;
			if (format == PixFrmt.bgra32) return 3;
			throw new Exception("invalid pixel format");
		}
	}
}
