using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace odm.ui.views {

	/// <summary>
	/// Saves a metadata stream to a new file per session, as JSON Lines: one object per line, with "time" and
	/// either "xml" (a document), "error" and "text" (an unreadable document), or "dropped" (a reason).
	/// The file is created with the first line. Errors don't stop the stream, see Error.
	/// </summary>
	public class MetadataCapture : IDisposable {
		readonly object gate = new object();
		readonly string directory;
		StreamWriter writer;
		bool closed;

		public MetadataCapture(string directory) {
			this.directory = directory;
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
			var name = "metadata-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
			for (var i = 1; ; ++i) {
				var path = Path.Combine(directory, name + (i == 1 ? "" : "-" + i) + ".jsonl");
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
