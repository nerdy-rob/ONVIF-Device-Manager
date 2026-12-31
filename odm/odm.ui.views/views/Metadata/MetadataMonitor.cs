using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;
using odm.player;

namespace odm.ui.views {

	/// <summary>What has been seen of one event topic from one source.</summary>
	public class TopicSummary {
		public string Topic { get; internal set; }
		public string Source { get; internal set; }
		public int Count { get; internal set; }
		public DateTime LastReceived { get; internal set; }
		public string Operation { get; internal set; }
		public string LastValues { get; internal set; }

		internal TopicSummary Clone() {
			return (TopicSummary)MemberwiseClone();
		}
	}

	/// <summary>
	/// Counts the metadata documents of a stream, and summarizes their contents by topic.
	/// Can be used from several threads.
	/// </summary>
	public class MetadataMonitor {
		//a camera could put changing values in the source, so the list has to be limited
		public const int MaxTopics = 500;

		readonly object gate = new object();
		readonly Dictionary<string, TopicSummary> byKey = new Dictionary<string, TopicSummary>();
		readonly List<TopicSummary> topics = new List<TopicSummary>();
		DateTime? lastReceived;
		int received, packetLoss, tooLarge, unreadable;

		public int Received { get { lock (gate) { return received; } } }
		public int PacketLoss { get { lock (gate) { return packetLoss; } } }
		public int TooLarge { get { lock (gate) { return tooLarge; } } }
		public int Unreadable { get { lock (gate) { return unreadable; } } }

		/// <summary>When the last complete document arrived (UTC), or null.</summary>
		public DateTime? LastReceived { get { lock (gate) { return lastReceived; } } }

		/// <summary>A complete document has arrived, readable or not.</summary>
		public void OnReceived() {
			lock (gate) {
				++received;
				lastReceived = DateTime.UtcNow;
			}
		}

		/// <summary>The last document that arrived could not be parsed.</summary>
		public void OnUnreadable() {
			lock (gate) { ++unreadable; }
		}

		/// <summary>A document was discarded before it was complete.</summary>
		public void OnDropped(MetadataDropReason reason) {
			lock (gate) {
				if (reason == MetadataDropReason.TooLarge) {
					++tooLarge;
				} else {
					++packetLoss;
				}
			}
		}

		public string StatusText {
			get {
				lock (gate) {
					return string.Format(
						"Metadata documents: {0} received, {1} lost in transit, {2} too large, {3} unreadable",
						received, packetLoss, tooLarge, unreadable);
				}
			}
		}

		/// <summary>The counts in a few words, with only the problems that occurred.</summary>
		public string CountsText {
			get {
				lock (gate) {
					var text = received == 1 ? "1 document" : received + " documents";
					if (packetLoss > 0) {
						text += ", " + packetLoss + " lost in transit";
					}
					if (tooLarge > 0) {
						text += ", " + tooLarge + " too large";
					}
					if (unreadable > 0) {
						text += ", " + unreadable + " unreadable";
					}
					return packetLoss + tooLarge + unreadable > 0 || received == 0 ? text : text + ", none lost";
				}
			}
		}

		/// <summary>The topics in the order in which they were first seen.</summary>
		public TopicSummary[] GetTopics() {
			lock (gate) {
				return topics.Select(t => t.Clone()).ToArray();
			}
		}

		/// <summary>Adds the contents of a document to the topic list.</summary>
		public void AddDocument(XmlDocument xml, DateTime time) {
			if (xml.DocumentElement == null) {
				return;
			}
			foreach (var section in Elements(xml.DocumentElement)) {
				var notifications = Elements(section, "NotificationMessage").ToArray();
				if (notifications.Length > 0) {
					foreach (var notification in notifications) {
						AddNotification(notification, time);
					}
				} else if (section.LocalName == "VideoAnalytics") {
					foreach (var frame in Elements(section, "Frame")) {
						Add("(scene description)", "", null, DescribeFrame(frame), time);
					}
				} else if (section.LocalName != "Event") {
					Add("(" + section.LocalName + ")", "", null, "", time);
				}
			}
		}

		void AddNotification(XmlElement notification, DateTime time) {
			var topicElement = Elements(notification, "Topic").FirstOrDefault();
			var topic = topicElement == null ? "(no topic)" : topicElement.InnerText.Trim();

			//wsnt:Message contains tt:Message
			var message = Elements(notification, "Message").SelectMany(m => Elements(m, "Message")).FirstOrDefault();
			if (message == null) {
				Add(topic, "", null, "", time);
				return;
			}
			var values = DescribeItems(message, "Key").Concat(DescribeItems(message, "Data"));
			Add(topic, Join(DescribeItems(message, "Source")), message.GetAttribute("PropertyOperation"), Join(values), time);
		}

		void Add(string topic, string source, string operation, string values, DateTime time) {
			lock (gate) {
				var key = topic + "\n" + source;
				TopicSummary summary;
				if (!byKey.TryGetValue(key, out summary)) {
					if (topics.Count >= MaxTopics) {
						return;
					}
					summary = new TopicSummary { Topic = topic, Source = source };
					byKey.Add(key, summary);
					topics.Add(summary);
				}
				++summary.Count;
				summary.LastReceived = time;
				summary.Operation = operation ?? "";
				summary.LastValues = values;
			}
		}

		internal static string DescribeFrame(XmlElement frame) {
			var objects = Elements(frame, "Object").ToArray();
			var types = objects
				.Select(o => ObjectType(o))
				.Where(t => t != null)
				.GroupBy(t => t)
				.Select(g => g.Key + "=" + g.Count());
			return Join(new[] { "Objects=" + objects.Length }.Concat(types));
		}

		//Appearance/Class/Type, or Appearance/Class/ClassCandidate/Type in the older schema
		static string ObjectType(XmlElement obj) {
			return Elements(obj, "Appearance")
				.SelectMany(a => Elements(a, "Class"))
				.SelectMany(c => Elements(c, "Type").Concat(Elements(c, "ClassCandidate").SelectMany(cc => Elements(cc, "Type"))))
				.Select(t => t.InnerText.Trim())
				.FirstOrDefault();
		}

		internal static IEnumerable<string> DescribeItems(XmlElement message, string list) {
			return Elements(message, list).SelectMany(l => Elements(l)).Select(item =>
				item.LocalName == "SimpleItem"
					? item.GetAttribute("Name") + "=" + item.GetAttribute("Value")
					: item.GetAttribute("Name") + "=<" + item.LocalName + ">");
		}

		internal static string Join(IEnumerable<string> parts) {
			return string.Join(", ", parts.ToArray());
		}

		//namespaces are ignored: cameras don't agree on them
		internal static IEnumerable<XmlElement> Elements(XmlElement parent, string localName = null) {
			return parent.ChildNodes.OfType<XmlElement>().Where(e => localName == null || e.LocalName == localName);
		}
	}
}
