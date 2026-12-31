using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace odm.ui.views {

	/// <summary>One line of the event list: an event, a scene description or another part of a metadata document.</summary>
	public class MetadataEvent {
		readonly XmlElement xml;

		internal MetadataEvent(XmlElement xml, DateTime time) {
			this.xml = xml;
			TimeUtc = time;
			Topic = Source = Rule = ObjectId = Values = StateText = Key = "";
		}

		public DateTime TimeUtc { get; private set; }
		public string Time { get { return TimeUtc.ToLocalTime().ToString("HH:mm:ss"); } }
		/// <summary>What happened, in words.</summary>
		public string Name { get; internal set; }
		/// <summary>The topic as the camera sent it, or an empty string.</summary>
		public string Topic { get; internal set; }
		/// <summary>False for scene descriptions and PTZ positions, which cameras send all the time.</summary>
		public bool IsEvent { get; internal set; }
		/// <summary>Whether the thing that the event is about is going on, or null if the event doesn't say.</summary>
		public bool? State { get; internal set; }
		public string StateText { get; internal set; }
		public bool IsDeleted { get; internal set; }
		public string Source { get; internal set; }
		public string Rule { get; internal set; }
		public string ObjectId { get; internal set; }
		public string Values { get; internal set; }
		/// <summary>Same for all events about one thing, whichever object caused them.</summary>
		internal string Key { get; set; }

		/// <summary>Where it comes from: the rule if there is one.</summary>
		public string Where { get { return Rule != "" ? Rule : Source; } }

		public string Summary {
			get { return string.Join("   ", new[] { Where, Values }.Where(t => t != "").ToArray()); }
		}

		/// <summary>The part of the document that the line is about, as indented text.</summary>
		public string Xml {
			get {
				var text = new StringBuilder();
				var settings = new XmlWriterSettings { Indent = true, OmitXmlDeclaration = true, CheckCharacters = false };
				using (var writer = XmlWriter.Create(new StringWriter(text), settings)) {
					xml.WriteTo(writer);
				}
				const int max = 100000;
				return text.Length <= max ? text.ToString() : text.ToString(0, max) + "\n(cut off here)";
			}
		}
	}

	/// <summary>Turns metadata documents into lines for the event list.</summary>
	public static class MetadataEventReader {
		//what the ONVIF specifications and the cameras call the state of an event
		static readonly string[] stateNames = { "State", "LogicalState", "Active", "Failed", "Lost" };
		static readonly Regex wordStart = new Regex("(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])");

		public static List<MetadataEvent> Read(XmlDocument document, DateTime timeUtc) {
			var events = new List<MetadataEvent>();
			if (document.DocumentElement == null) {
				return events;
			}
			foreach (var section in MetadataMonitor.Elements(document.DocumentElement)) {
				var notifications = MetadataMonitor.Elements(section, "NotificationMessage").ToArray();
				if (notifications.Length > 0) {
					events.AddRange(notifications.Select(n => ReadNotification(n, timeUtc)));
				} else if (section.LocalName == "VideoAnalytics") {
					events.AddRange(MetadataMonitor.Elements(section, "Frame").Select(frame =>
						new MetadataEvent(frame, timeUtc) { Name = "Scene description", Values = Clean(MetadataMonitor.DescribeFrame(frame)) }));
				} else if (section.LocalName != "Event") {
					events.Add(new MetadataEvent(section, timeUtc) { Name = Clean(section.LocalName) });
				}
			}
			return events;
		}

		static MetadataEvent ReadNotification(XmlElement notification, DateTime timeUtc) {
			var topicElement = MetadataMonitor.Elements(notification, "Topic").FirstOrDefault();
			var topic = topicElement == null ? "" : topicElement.InnerText.Trim();
			var result = new MetadataEvent(notification, timeUtc) { IsEvent = true, Topic = Clean(topic), Name = Clean(NameOf(topic)) };

			//wsnt:Message contains tt:Message
			var message = MetadataMonitor.Elements(notification, "Message").SelectMany(m => MetadataMonitor.Elements(m, "Message")).FirstOrDefault();
			if (message == null) {
				return result;
			}
			var source = Items(message, "Source");
			var key = Items(message, "Key");
			var data = Items(message, "Data");
			var operation = message.GetAttribute("PropertyOperation");

			result.Source = Clean(MetadataMonitor.Join(MetadataMonitor.DescribeItems(message, "Source")));
			result.Rule = Clean(Value(source, "Rule", "RuleName"));
			//older cameras send the object as the key, newer ones as data
			result.ObjectId = Clean(Value(key.Concat(data), "ObjectId"));
			result.Values = Clean(MetadataMonitor.Join(
				MetadataMonitor.DescribeItems(message, "Key").Concat(MetadataMonitor.DescribeItems(message, "Data"))));
			result.State = data.Where(item => IsStateName(item.Key)).Select(item => ParseState(item.Value)).FirstOrDefault(state => state != null);
			result.IsDeleted = operation == "Deleted";
			result.StateText = Describe(result.State, operation);
			result.Key = string.Join("\n", new[] { EventTopic.Normalize(topic) }
				.Concat(source.Concat(key.Where(item => !Same(item.Key, "ObjectId"))).Select(item => item.Key + "=" + item.Value)).ToArray());
			return result;
		}

		static string Describe(bool? state, string operation) {
			if (operation == "Deleted") {
				return "Removed";
			}
			if (state == null) {
				return "";
			}
			//Initialized reports how things are when the stream starts, not that something has just happened
			if (operation == "Initialized") {
				return state.Value ? "Already on" : "Off";
			}
			return state.Value ? "Started" : "Ended";
		}

		/// <summary>The topic in words, such as "Line crossed" for tns1:RuleEngine/LineDetector/Crossed.</summary>
		public static string NameOf(string topic) {
			var name = EventTopic.Normalize(topic);
			if (name == "") {
				return "Event without a topic";
			}
			if (EventTopic.Motion.Contains(name) || name == "VideoAnalytics/Motion") {
				return "Motion";
			}
			if (EventTopic.ObjectInside.Contains(name)) {
				return "Object inside field";
			}
			if (EventTopic.Loitering.Contains(name)) {
				return "Loitering";
			}
			if (EventTopic.Abandoned.Contains(name)) {
				return "Object abandoned";
			}
			if (EventTopic.LineCrossed.Contains(name)) {
				return "Line crossed";
			}
			var parts = name.Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
			if (parts.Length == 0) {
				return name;
			}
			var words = Words(parts[parts.Length - 1]);
			//a single word such as "Counter" says too little
			if (words.Count == 1 && parts.Length > 1) {
				words = Words(parts[parts.Length - 2]).Concat(words).ToList();
			}
			var text = string.Join(" ", words.Select((word, i) => i == 0 || IsAcronym(word) ? word : word.ToLowerInvariant()).ToArray());
			return text.Substring(0, 1).ToUpperInvariant() + text.Substring(1);
		}

		static List<string> Words(string name) {
			var words = wordStart.Split(name).SelectMany(w => w.Split(new[] { '_', ' ' }, StringSplitOptions.RemoveEmptyEntries)).ToList();
			return words.Count > 0 ? words : new List<string> { name };
		}

		static bool IsAcronym(string word) {
			return word.Length > 1 && word == word.ToUpperInvariant();
		}

		static bool IsStateName(string name) {
			return stateNames.Any(n => Same(n, name)) || Regex.IsMatch(name, "^(Is|Has)[A-Z]");
		}

		static bool? ParseState(string value) {
			switch (value.Trim().ToLowerInvariant()) {
				case "true":
				case "1":
					return true;
				case "false":
				case "0":
					return false;
				default:
					return null;
			}
		}

		static List<KeyValuePair<string, string>> Items(XmlElement message, string list) {
			return MetadataMonitor.Elements(message, list)
				.SelectMany(l => MetadataMonitor.Elements(l, "SimpleItem"))
				.Select(item => new KeyValuePair<string, string>(item.GetAttribute("Name"), item.GetAttribute("Value")))
				.ToList();
		}

		static string Value(IEnumerable<KeyValuePair<string, string>> items, params string[] names) {
			return items.Where(item => names.Any(name => Same(name, item.Key))).Select(item => item.Value).FirstOrDefault() ?? "";
		}

		static bool Same(string a, string b) {
			return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
		}

		//the text comes from the camera: keep it on one line, and short enough to show
		static string Clean(string text) {
			var clean = new string(text.Take(300).Select(c => char.IsControl(c) || char.IsWhiteSpace(c) ? ' ' : c).ToArray()).Trim();
			return text.Length > 300 ? clean + "\u2026" : clean;
		}
	}

	/// <summary>Something that a camera has reported as started, and not yet as ended.</summary>
	public class ActiveEvent {
		internal ActiveEvent(MetadataEvent started) {
			First = Last = started;
		}

		internal MetadataEvent First { get; private set; }
		internal MetadataEvent Last { get; set; }

		public string Name { get { return Last.Name; } }
		public string Topic { get { return Last.Topic; } }
		public string Detail {
			get {
				var parts = new[] { Last.Where, Last.ObjectId == "" ? "" : "object " + Last.ObjectId, "since " + First.Time };
				return string.Join(", ", parts.Where(p => p != "").ToArray());
			}
		}
	}

	/// <summary>Keeps track of what is going on, from the events that start and end it.</summary>
	public class ActiveEvents {
		//a camera could put changing values in the source, so the list has to be limited
		public const int Max = 100;

		readonly List<ActiveEvent> items = new List<ActiveEvent>();

		/// <summary>Another number whenever the list has changed.</summary>
		public int Version { get; private set; }

		public void Clear() {
			items.Clear();
			++Version;
		}

		/// <summary>The latest to start comes first.</summary>
		public ActiveEvent[] Items { get { return items.ToArray(); } }

		/// <summary>Returns true if the list has changed.</summary>
		public bool Update(MetadataEvent e) {
			var changed = Change(e);
			if (changed) {
				++Version;
			}
			return changed;
		}

		bool Change(MetadataEvent e) {
			if (!e.IsEvent) {
				return false;
			}
			if (e.State == false || e.IsDeleted) {
				//an end that names no object ends them all
				return items.RemoveAll(item => item.Last.Key == e.Key
					&& (e.ObjectId == "" || item.Last.ObjectId == "" || item.Last.ObjectId == e.ObjectId)) > 0;
			}
			if (e.State != true) {
				return false;
			}
			var known = items.FirstOrDefault(item => item.Last.Key == e.Key && item.Last.ObjectId == e.ObjectId);
			if (known != null) {
				known.Last = e;
				return false;
			}
			items.Insert(0, new ActiveEvent(e));
			if (items.Count > Max) {
				items.RemoveAt(Max);
			}
			return true;
		}
	}
}
