using System;

namespace odm.ui.views {

	public enum MetadataHealthState { Waiting, Receiving, Quiet, Problem }

	/// <summary>Says in one line whether a metadata stream works.</summary>
	public class MetadataHealth {
		static readonly TimeSpan quietAfter = TimeSpan.FromSeconds(10);

		MetadataHealth(MetadataHealthState state, string headline, string hint = "") {
			State = state;
			Headline = headline;
			Hint = hint;
		}

		public MetadataHealthState State { get; private set; }
		public string Headline { get; private set; }
		/// <summary>What to do about it, or an empty string.</summary>
		public string Hint { get; private set; }

		/// <param name="last">when the last document arrived, or null</param>
		/// <param name="error">why the stream could not be started, or null</param>
		public static MetadataHealth Of(DateTime started, DateTime? last, DateTime now, string error) {
			if (error != null) {
				return new MetadataHealth(MetadataHealthState.Problem, "The stream could not be started", error);
			}
			if (last == null) {
				if (now - started < quietAfter) {
					return new MetadataHealth(MetadataHealthState.Waiting, "Waiting for metadata\u2026");
				}
				return new MetadataHealth(MetadataHealthState.Problem, "No metadata has arrived for " + Duration(now - started),
					"The camera may not send metadata in this profile, or only when something happens.");
			}
			if (now - last.Value < quietAfter) {
				return new MetadataHealth(MetadataHealthState.Receiving, "Receiving metadata");
			}
			return new MetadataHealth(MetadataHealthState.Quiet, "Quiet for " + Duration(now - last.Value),
				"Some cameras only send metadata when something happens.");
		}

		static string Duration(TimeSpan time) {
			var seconds = (int)time.TotalSeconds;
			return seconds < 60 ? seconds + " s"
				: seconds < 3600 ? seconds / 60 + " min"
				: seconds / 3600 + " h " + seconds / 60 % 60 + " min";
		}
	}
}
