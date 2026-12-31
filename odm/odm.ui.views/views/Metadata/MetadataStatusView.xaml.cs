using System;
using System.Reactive.Disposables;
using System.Windows.Controls;
using System.Windows.Threading;

namespace odm.ui.views {
	/// <summary>
	/// Shows the state of a metadata stream: how many documents arrived or were lost.
	/// </summary>
	public partial class MetadataStatusView : UserControl {
		public MetadataStatusView() {
			InitializeComponent();
		}

		/// <summary>Dispose the result to stop.</summary>
		public IDisposable Show(MetadataMonitor monitor) {
			return StartTimer(1000, () => status.Text = monitor.StatusText);
		}

		IDisposable StartTimer(int milliseconds, Action action) {
			action();
			var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(milliseconds), DispatcherPriority.Background, (s, e) => action(), Dispatcher);
			timer.Start();
			return Disposable.Create(timer.Stop);
		}
	}
}
