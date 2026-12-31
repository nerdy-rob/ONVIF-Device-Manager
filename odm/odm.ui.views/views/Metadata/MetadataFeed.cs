using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Xml;
using odm.player;

namespace odm.ui.views {

	/// <summary>
	/// Reads the documents of a metadata stream, counts and saves them, and keeps the latest ones until the
	/// screen takes them. The stream never waits for the screen: if that is too slow, the oldest are not shown.
	/// </summary>
	public class MetadataFeed : IDisposable {
		public const int MaxPending = 1000;

		readonly object gate = new object();
		readonly Queue<XmlDocument> pending = new Queue<XmlDocument>();
		readonly MetadataCapture capture;
		int notShown;

		/// <param name="capture">where to save the stream, or null</param>
		public MetadataFeed(MetadataCapture capture) {
			this.capture = capture;
			Monitor = new MetadataMonitor();
		}

		public MetadataMonitor Monitor { get; private set; }

		public IMetadataReceiver CreateReceiver() {
			return new MetadataFramer(Receive, Drop);
		}

		public void Receive(Stream stream) {
			var time = DateTime.UtcNow;
			var bytes = ReadAll(stream);
			Monitor.OnReceived();
			var xml = new XmlDocument { XmlResolver = null };
			try {
				//tolerate what can be tolerated, but don't let a document expand entities or load anything
				var settings = new XmlReaderSettings { CheckCharacters = false, DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
				using (var reader = XmlReader.Create(new MemoryStream(bytes), settings)) {
					xml.Load(reader);
				}
			} catch (XmlException err) {
				Monitor.OnUnreadable();
				if (capture != null) {
					capture.WriteUnreadable(time, err.Message, Encoding.UTF8.GetString(bytes));
				}
				return;
			}
			if (capture != null) {
				capture.WriteDocument(time, xml.OuterXml);
			}
			Monitor.AddDocument(xml, time);
			if (!xml.DocumentElement.HasChildNodes) {
				return;
			}
			lock (gate) {
				pending.Enqueue(xml);
				if (pending.Count > MaxPending) {
					pending.Dequeue();
					++notShown;
				}
			}
		}

		void Drop(MetadataDropReason reason) {
			Monitor.OnDropped(reason);
			if (capture != null) {
				capture.WriteDropped(DateTime.UtcNow, reason.ToString());
			}
		}

		/// <summary>Takes up to max documents that haven't been shown yet, oldest first.</summary>
		public List<XmlDocument> TakePending(int max) {
			var documents = new List<XmlDocument>();
			lock (gate) {
				while (pending.Count > 0 && documents.Count < max) {
					documents.Add(pending.Dequeue());
				}
			}
			return documents;
		}

		/// <summary>The counts, and below them where the stream is saved.</summary>
		public string StatusText {
			get {
				var text = Monitor.CountsText;
				lock (gate) {
					if (notShown > 0) {
						text += ", " + notShown + " not shown because the screen was too slow";
					}
				}
				if (capture != null) {
					if (capture.Error != null) {
						text += "\nSaving to disk has stopped: " + capture.Error;
					} else if (capture.FilePath != null) {
						text += "\nSaving to " + capture.FilePath;
					}
				}
				return text;
			}
		}

		public void Dispose() {
			if (capture != null) {
				capture.Dispose();
			}
		}

		//the stream may be in the player process: read it in few, large steps
		static byte[] ReadAll(Stream stream) {
			var bytes = new MemoryStream();
			var buffer = new byte[64 * 1024];
			int count;
			while ((count = stream.Read(buffer, 0, buffer.Length)) > 0) {
				bytes.Write(buffer, 0, count);
			}
			return bytes.ToArray();
		}
	}
}
