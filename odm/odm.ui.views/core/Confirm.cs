using System.Windows;

namespace odm.ui.core {

	/// <summary>Asks before something that is hard or impossible to undo.</summary>
	public static class Confirm {
		/// <summary>Returns true only if the user agrees. Cancel is the default, so Enter does nothing.</summary>
		public static bool Ask(string question) {
			return MessageBox.Show(question, "OnvifLens", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) == MessageBoxResult.OK;
		}
	}
}
