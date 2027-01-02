using System;

namespace odm.ui.core {

	/// <summary>An address that a camera gives for its video or its snapshot, made ready to paste elsewhere.</summary>
	public static class CameraAddress {
		/// <summary>
		/// The whole address, without a user name and password if the camera put them in.
		/// Null if the camera gave none that can be used.
		/// </summary>
		/// <param name="service">address of the camera's service, for cameras that only give a path</param>
		public static string ToCopy(string address, string service = null) {
			if (String.IsNullOrWhiteSpace(address)) {
				return null;
			}
			address = address.Trim();
			Uri uri;
			//(on some systems a path alone counts as an absolute file address)
			if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.IsFile) {
				Uri baseUri;
				if (!Uri.TryCreate(service, UriKind.Absolute, out baseUri) || !Uri.TryCreate(baseUri, address, out uri) || uri.IsFile) {
					return null;
				}
				address = uri.OriginalString;
			}
			if (uri.UserInfo == "") {
				return address;
			}
			//only the login goes: the rest stays as the camera wrote it
			var start = address.IndexOf("://", StringComparison.Ordinal) + 3;
			var end = address.IndexOfAny(new[] { '/', '?', '#' }, start);
			var at = address.LastIndexOf('@', (end < 0 ? address.Length : end) - 1);
			return at < start ? address : address.Remove(start, at + 1 - start);
		}
	}
}
