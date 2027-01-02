using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace odm.ui.views {

	/// <summary>
	/// Saves a metadata stream, or the events of a device, to a new file per session, as JSON Lines: one object per line, with "time" and
	/// either "xml" (a document), "error" and "text" (an unreadable document), or "dropped" (a reason).
	/// The file is created with the first line. Errors don't stop the stream, see Error.
	/// </summary>
	public class MetadataCapture : IDisposable {
		readonly object gate = new object();
		readonly string directory;
		readonly string name;
		StreamWriter writer;
		bool closed;

		/// <param name="name">what the name of the file starts with</param>
		public MetadataCapture(string directory, string name = "metadata") {
			this.directory = directory;
			//an IPv6 address has colons
			this.name = string.Concat(name.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
		}

		/// <summary>null until something has been saved</summary>
		public string FilePath { get; private set; }

		/// <summary>Why saving has stopped, or null.</summary>
		public string Error { get; private set; }

		public void WriteDocument(DateTime timeUtc, string xml) {
			WriteLine(timeUtc, ",\"xml\":" + Quote(xml));
		}

		public void WriteUnreadable(DateTime timeUtc, string error, string text) {
			WriteLine(timeUtc, ",\"error\":" + Quote(error) + ",\"text\":" + Quote(text));
		}

		public void WriteDropped(DateTime timeUtc, string reason) {
			WriteLine(timeUtc, ",\"dropped\":" + Quote(reason));
		}

		/// <summary>Where the file is or why saving has stopped, on a line of its own, or an empty string.</summary>
		public string StatusLine {
			get {
				return Error != null ? "\nSaving to disk has stopped: " + Error : FilePath != null ? "\nSaving to " + FilePath : "";
			}
		}

		void WriteLine(DateTime timeUtc, string fields) {
			lock (gate) {
				if (closed) {
					return;
				}
				try {
					if (writer == null) {
						writer = CreateFile();
					}
					writer.Write("{\"time\":\"" + timeUtc.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture) + "\"" + fields + "}\n");
					writer.Flush();
				} catch (Exception err) {
					Error = err.Message;
					Close();
				}
			}
		}

		StreamWriter CreateFile() {
			Directory.CreateDirectory(directory);
			var start = name + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
			for (var i = 1; ; ++i) {
				var path = Path.GetFullPath(Path.Combine(directory, start + (i == 1 ? "" : "-" + i) + ".jsonl"));
				if (File.Exists(path)) {
					continue;
				}
				//CreateNew never overwrites, FileShare.Read lets other programs read along
				var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
				FilePath = path;
				return new StreamWriter(file, new UTF8Encoding(false));
			}
		}

		static string Quote(string text) {
			var json = new StringBuilder("\"");
			foreach (var c in text ?? "") {
				if (c == '"' || c == '\\') {
					json.Append('\\').Append(c);
				} else if (c == '\n') {
					json.Append("\\n");
				} else if (c == '\r') {
					json.Append("\\r");
				} else if (c == '\t') {
					json.Append("\\t");
				} else if (c < ' ' || c == '\u2028' || c == '\u2029') {
					json.Append("\\u").Append(((int)c).ToString("x4"));
				} else {
					json.Append(c);
				}
			}
			return json.Append('"').ToString();
		}

		void Close() {
			closed = true;
			if (writer != null) {
				try {
					writer.Dispose();
				} catch (IOException) {
					//the disk is full: the rest can't be saved
				}
				writer = null;
			}
		}

		public void Dispose() {
			lock (gate) {
				Close();
			}
		}
	}
}
