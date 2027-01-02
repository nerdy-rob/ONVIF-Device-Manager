using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using utils;

namespace odm.ui.core {

	/// <summary>
	/// The devices that the user keeps at the top of the list, by address ("host:port"), one on a line.
	/// Nothing about it is sent to a device.
	/// </summary>
	public class PinnedDevices {
		public static readonly PinnedDevices Instance = new PinnedDevices(AppDefaults.ConfigFolderPath + "pinned.txt");

		readonly string path;
		readonly HashSet<string> keys;

		public PinnedDevices(string path) {
			this.path = path;
			keys = new HashSet<string>(Load(path));
		}

		/// <summary>A device can have several addresses, and not all of them are there every time. One is enough.</summary>
		public bool Contains(IEnumerable<Uri> uris) {
			return DeviceLogins.KeysFor(uris).Any(keys.Contains);
		}

		public void Set(IEnumerable<Uri> uris, bool pinned) {
			var changed = false;
			foreach (var key in DeviceLogins.KeysFor(uris)) {
				changed |= pinned ? keys.Add(key) : keys.Remove(key);
			}
			if (changed) {
				Save();
			}
		}

		static IEnumerable<string> Load(string path) {
			try {
				if (File.Exists(path)) {
					return File.ReadAllLines(path).Select(line => line.Trim()).Where(line => line != "");
				}
			} catch (Exception err) {
				dbg.Error(err);
			}
			return new string[0];
		}

		void Save() {
			try {
				File.WriteAllLines(path, keys.OrderBy(key => key, StringComparer.Ordinal));
			} catch (Exception err) {
				dbg.Error(err);
			}
		}
	}
}
