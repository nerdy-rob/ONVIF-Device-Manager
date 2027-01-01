using System;

namespace odm.ui.core {
	/// <summary>
	/// Sends one command at a time, and after it only the newest of those that came in meanwhile. So a "stop"
	/// can't overtake the "move" that it ends, which would leave a camera moving. For use on one thread.
	/// </summary>
	public class LatestOnly<T> {
		readonly Action<T, Action> send;
		bool busy, waiting;
		T next;

		/// <param name="send">starts a command and calls the action when it has ended, well or not</param>
		public LatestOnly(Action<T, Action> send) {
			this.send = send;
		}

		public void Set(T command) {
			if (busy) {
				next = command;
				waiting = true;
				return;
			}
			busy = true;
			send(command, Ended);
		}

		void Ended() {
			busy = false;
			if (waiting) {
				waiting = false;
				Set(next);
			}
		}
	}
}
