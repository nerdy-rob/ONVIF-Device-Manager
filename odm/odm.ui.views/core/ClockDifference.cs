using System;
using System.Collections.Generic;
using System.Linq;

namespace odm.ui.core {

	/// <summary>How far the clock of a device is from the one of this PC.</summary>
	public static class ClockDifference {
		//devices tell whole seconds, and the answer takes a moment to arrive
		static readonly TimeSpan uncertainty = TimeSpan.FromSeconds(2);

		/// <param name="deviceUtc">what the device answered, moved on by the time since then</param>
		public static string Describe(DateTime deviceUtc, DateTime pcUtc) {
			//the device left out a part of a second: half a second, on average
			var difference = deviceUtc.AddSeconds(0.5) - pcUtc;
			var size = difference.Duration();
			if (size <= uncertainty) {
				return "The same as this PC's clock, to within 2 seconds.";
			}
			return Length(size) + (difference > TimeSpan.Zero ? " ahead of" : " behind") + " this PC's clock. The times in its events and recordings differ by as much.";
		}

		static string Length(TimeSpan size) {
			size = TimeSpan.FromSeconds(Math.Round(size.TotalSeconds));
			var parts = new List<string>();
			Action<int, string> add = (count, unit) => {
				if (count > 0) {
					parts.Add(count + " " + unit + (count == 1 ? "" : "s"));
				}
			};
			add(size.Days, "day");
			add(size.Hours, "hour");
			add(size.Minutes, "minute");
			add(size.Seconds, "second");
			//the two largest say enough
			return string.Join(" ", parts.Take(2));
		}
	}
}
