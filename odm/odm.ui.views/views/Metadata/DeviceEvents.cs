using System;
using System.Collections.Generic;
using System.Xml;
using TopicExpressionType = onvif.services.TopicExpressionType;

namespace odm.ui.views {

	/// <summary>Where the event list gets its lines from. Used on the UI thread only.</summary>
	public interface IEventSource {
		MetadataMonitor Monitor { get; }
		/// <summary>What is going on now.</summary>
		ActiveEvents Active { get; }
		MetadataHealth GetHealth(DateTime now);
		/// <summary>How much has arrived, or an empty string.</summary>
		string CountsText { get; }
		/// <summary>True if trying again could help.</summary>
		bool HasFailed { get; }
		/// <summary>Takes the lines that haven't been taken yet, oldest first.</summary>
		/// <param name="max">the most documents to read, so that a busy source can't freeze the window</param>
		List<MetadataEvent> Take(int max);
		/// <summary>Forgets the lines, so that they don't come back when the page is opened again.</summary>
		void Clear();
	}

	/// <summary>The metadata stream as a source of the event list.</summary>
	class FeedEvents : IEventSource {
		readonly MetadataFeed feed;
		readonly DateTime started;

		public FeedEvents(MetadataFeed feed, DateTime started) {
			this.feed = feed;
			this.started = started;
			Active = new ActiveEvents();
		}

		public MetadataMonitor Monitor { get { return feed.Monitor; } }
		public ActiveEvents Active { get; private set; }
		public bool HasFailed { get { return false; } }

		public MetadataHealth GetHealth(DateTime now) {
			return MetadataHealth.Of(started, Monitor.LastReceived, now, null);
		}

		public string CountsText {
			get { return Monitor.Received == 0 && Monitor.PacketLoss + Monitor.TooLarge == 0 ? "" : feed.StatusText; }
		}

		public List<MetadataEvent> Take(int max) {
			var now = DateTime.UtcNow;
			var events = new List<MetadataEvent>();
			foreach (var xml in feed.TakePending(max)) {
				events.AddRange(MetadataEventReader.Read(xml, now));
			}
			events.ForEach(e => Active.Update(e));
			return events;
		}

		public void Clear() { }
	}

	/// <summary>
	/// The events that a device sends to an event subscription. They are collected from the moment that the device
	/// is chosen, so they outlive the page that shows them. Used on the UI thread only.
	/// </summary>
	public class DeviceEvents : IDisposable {
		public const int Max = 1000;

		readonly List<MetadataEvent> events = new List<MetadataEvent>();
		//how many events have left the list, so that a reader knows where it was
		long removed;
		DateTime started = DateTime.UtcNow;
		string error;

		public DeviceEvents() {
			Monitor = new MetadataMonitor();
			Active = new ActiveEvents();
		}

		public MetadataMonitor Monitor { get; private set; }
		public ActiveEvents Active { get; private set; }

		/// <summary>Where to save what arrives, or null.</summary>
		public MetadataCapture Capture { get; set; }

		public void Dispose() {
			if (Capture != null) {
				Capture.Dispose();
			}
		}

		/// <summary>A new subscription starts. The device then reports again what is going on.</summary>
		public void Restart() {
			started = DateTime.UtcNow;
			error = null;
			Active.Clear();
		}

		/// <summary>There is no subscription, or no longer.</summary>
		public void Fail(string message) {
			error = message;
			//nothing will tell when these end
			Active.Clear();
		}

		public void Add(XmlDocument notification, DateTime timeUtc) {
			if (Capture != null) {
				Capture.WriteDocument(timeUtc, notification.OuterXml);
			}
			Monitor.OnReceived();
			Monitor.AddDocument(notification, timeUtc);
			foreach (var e in MetadataEventReader.Read(notification, timeUtc)) {
				Active.Update(e);
				events.Add(e);
			}
			Trim(Max);
		}

		void Trim(int max) {
			var surplus = events.Count - max;
			if (surplus > 0) {
				events.RemoveRange(0, surplus);
				removed += surplus;
			}
		}

		/// <summary>Starts to read the events, from the oldest that is still there.</summary>
		public IEventSource Read() {
			return new Reader(this);
		}

		/// <summary>Puts a notification into a document of the same form as a metadata stream has.</summary>
		public static XmlDocument ToDocument(TopicExpressionType topic, XmlElement message) {
			const string tt = "http://www.onvif.org/ver10/schema";
			const string wsnt = "http://docs.oasis-open.org/wsn/b-2";
			var xml = new XmlDocument { XmlResolver = null };
			var root = xml.AppendChild(xml.CreateElement("tt", "MetadataStream", tt));
			var holder = root.AppendChild(xml.CreateElement("tt", "Event", tt)).AppendChild(xml.CreateElement("wsnt", "NotificationMessage", wsnt));
			if (topic != null) {
				var topicElement = xml.CreateElement("wsnt", "Topic", wsnt);
				holder.AppendChild(topicElement);
				if (topic.Dialect != null) {
					topicElement.SetAttribute("Dialect", topic.Dialect);
				}
				foreach (var node in topic.Any ?? new XmlNode[0]) {
					topicElement.AppendChild(xml.ImportNode(node, true));
				}
			}
			if (message != null) {
				holder.AppendChild(xml.CreateElement("wsnt", "Message", wsnt)).AppendChild(xml.ImportNode(message, true));
			}
			return xml;
		}

		class Reader : IEventSource {
			readonly DeviceEvents owner;
			long position;

			public Reader(DeviceEvents owner) {
				this.owner = owner;
			}

			public MetadataMonitor Monitor { get { return owner.Monitor; } }
			public ActiveEvents Active { get { return owner.Active; } }
			public bool HasFailed { get { return owner.error != null; } }

			public MetadataHealth GetHealth(DateTime now) {
				return MetadataHealth.OfEvents(owner.started, Monitor.LastReceived, now, owner.error);
			}

			public string CountsText {
				get {
					if (Monitor.Received == 0) {
						return "";
					}
					return (Monitor.Received == 1 ? "1 event" : Monitor.Received + " events") + (owner.Capture == null ? "" : owner.Capture.StatusLine);
				}
			}

			//these have been read already, so there is no need to spread them
			public List<MetadataEvent> Take(int max) {
				var first = (int)Math.Max(0, position - owner.removed);
				position = owner.removed + owner.events.Count;
				return owner.events.GetRange(first, owner.events.Count - first);
			}

			public void Clear() {
				owner.Trim(0);
			}
		}
	}
}
