using System;
using System.Windows;
using System.Windows.Controls;

namespace odm.ui.controls {
	/// <summary>
	/// A button that also says when it goes down and up, with the mouse or the keyboard. It goes up when the
	/// pointer leaves it or the window loses the focus, so whatever it holds on to always ends.
	/// </summary>
	public class HoldButton : Button {
		public event Action<bool> Held;
		protected override void OnIsPressedChanged(DependencyPropertyChangedEventArgs e) {
			base.OnIsPressedChanged(e);
			var held = Held;
			if (held != null) {
				held((bool)e.NewValue);
			}
		}
	}
}
