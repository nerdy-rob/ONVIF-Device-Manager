using System;
using System.Reflection;

namespace odm.ui.core {

	/// <summary>The words for an error that no page has dealt with.</summary>
	public static class UnexpectedError {
		public static string Question(Exception error) {
			return "Something went wrong, and what you just did may not have been finished.\n\n" + Describe(error) +
				"\n\nKeep OnvifLens open? If it behaves oddly from now on, close it and start it again.";
		}

		/// <summary>What went wrong, without the exceptions that only wrap another one.</summary>
		public static string Describe(Exception error) {
			while (error.InnerException != null && (error is TargetInvocationException || error is AggregateException)) {
				error = error.InnerException;
			}
			return string.IsNullOrWhiteSpace(error.Message) ? error.GetType().Name : error.Message.Trim();
		}
	}
}
