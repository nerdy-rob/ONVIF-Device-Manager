using System;
using System.Linq;

namespace odm.ui.views {

	/// <summary>Decides which lines of the event list match what the user looks for.</summary>
	public static class EventSearch {
		/// <summary>True if every word is somewhere in the line or in its topic, in upper or lower case.</summary>
		public static bool Matches(MetadataEvent e, string search) {
			var words = (search ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
			if (words.Length == 0) {
				return true;
			}
			var text = string.Join("\n", e.Time, e.Name, e.StateText, e.Rule, e.Source, e.ObjectId, e.Values, e.Topic);
			return words.All(word => text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0);
		}
	}
}
