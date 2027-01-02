using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace odm.ui.core {

	/// <summary>Asks before something that is hard or impossible to undo.</summary>
	public static class Confirm {
		/// <summary>Returns true only if the user agrees. Cancel is the default, so Enter does nothing.</summary>
		public static bool Ask(string question) {
			return MessageBox.Show(question, "OnvifLens", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
		}

		/// <summary>The end of a question about several devices: how many, and which.</summary>
		public static string List(IEnumerable<string> names) {
			const int max = 10;
			var all = names.Select(n => string.IsNullOrWhiteSpace(n) ? "(no name)" : n.Trim()).ToArray();
			return (all.Length == 1 ? "1 device?" : all.Length + " devices?") + "\n\n" + string.Join("\n", all.Take(max))
				+ (all.Length > max ? "\nand " + (all.Length - max) + " more" : "");
		}
	}
}
