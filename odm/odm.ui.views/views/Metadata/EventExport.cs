using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace odm.ui.views {

	/// <summary>Writes the lines of the event list to a file.</summary>
	public static class EventExport {
		/// <summary>One line for each event, for a spreadsheet.</summary>
		public static void WriteCsv(TextWriter writer, IEnumerable<MetadataEvent> events) {
			writer.Write("Received,Event,State,Rule,Source,Object,Values,Topic\r\n");
			foreach (var e in events) {
				writer.Write(string.Join(",", new[] { Time(e), e.Name, e.StateText, e.Rule, e.Source, e.ObjectId, e.Values, e.Topic }.Select(Cell)) + "\r\n");
			}
		}

		/// <summary>Each event in words, followed by everything that the device sent about it.</summary>
		public static void WriteText(TextWriter writer, IEnumerable<MetadataEvent> events) {
			foreach (var e in events) {
				writer.Write(string.Join("   ", new[] { Time(e), e.Name, e.StateText, e.Summary }.Where(t => t != "")) + "\r\n");
				writer.Write(e.Xml + "\r\n\r\n");
			}
		}

		/// <summary>Writes the events as text if the name of the file ends with .txt, and otherwise as CSV.</summary>
		public static void Save(string path, IEnumerable<MetadataEvent> events) {
			//with a byte order mark, or Excel takes the text for another encoding
			using (var writer = new StreamWriter(path, false, new UTF8Encoding(true))) {
				if (string.Equals(Path.GetExtension(path), ".txt", StringComparison.OrdinalIgnoreCase)) {
					WriteText(writer, events);
				} else {
					WriteCsv(writer, events);
				}
			}
		}

		static string Time(MetadataEvent e) {
			return e.TimeUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
		}

		static string Cell(string text) {
			//the text comes from the device: a spreadsheet must not take it for a formula
			if (text != "" && "=+-@".IndexOf(text[0]) >= 0) {
				text = "'" + text;
			}
			return text.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0 ? text : "\"" + text.Replace("\"", "\"\"") + "\"";
		}
	}
}
