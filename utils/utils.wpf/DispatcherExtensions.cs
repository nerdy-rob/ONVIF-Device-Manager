using System;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Threading;
using System.Windows.Threading;

namespace utils {
	public static class DispatcherExtensions {
		/// <summary>runs each action on the dispatcher's thread, after what is already waiting there</summary>
		public static IScheduler AsScheduler(this Dispatcher dispatcher) {
			return new SynchronizationContextScheduler(new DispatcherSynchronizationContext(dispatcher));
		}
		/// <summary>observe on the thread that calls this</summary>
		public static IObservable<T> ObserveOnDispatcher<T>(this IObservable<T> source) {
			return source.ObserveOn(Dispatcher.CurrentDispatcher.AsScheduler());
		}
		public static void EnsureAccess(this DispatcherObject dispatcherObject, Action action) {
			var disp = dispatcherObject.Dispatcher;
			if (!disp.CheckAccess()) {
				disp.BeginInvoke(action);
			}
		}
		public static DispatcherOperation BeginInvoke(this Dispatcher dispatcher, Action action) {
			return dispatcher.BeginInvoke(action);
		}
		public static DispatcherOperation BeginInvoke(this DispatcherFrame dispatcherFrame, Action action) {
			return dispatcherFrame.Dispatcher.BeginInvoke(action);
		}
	}
}
