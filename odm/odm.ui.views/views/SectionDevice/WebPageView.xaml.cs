using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using odm.ui.controls;
using utils;

namespace odm.ui.views {
	/// <summary>
	/// The camera's own web page, shown by the engine of Microsoft Edge (WebView2).
	/// </summary>
	public partial class WebPageView : BasePropertyControl, IDisposable {
		bool disposed;
		Uri address;

		public WebPageView() {
			InitializeComponent();
			DataContext = this;
			// The default folder is beside the program, which an installed copy may not write to.
			// In private: nothing a camera's page stores, such as a login, stays on the disk.
			webContent.CreationProperties = new CoreWebView2CreationProperties {
				UserDataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OnvifLens", "WebView2"),
				IsInPrivateModeEnabled = true
			};
			webContent.SourceChanged += (s, a) => ShowState();
			webContent.NavigationCompleted += (s, a) => ShowState();
			navigateLeft.Click += (s, a) => webContent.GoBack();
			navigateRight.Click += (s, a) => webContent.GoForward();
			reload.Click += (s, a) => webContent.Reload();
			openBrowser.Click += (s, a) => OpenInBrowser(webContent.CoreWebView2 != null ? webContent.Source ?? address : address);
		}
		public LocalTitles Titles { get { return LocalTitles.instance; } }

		public async void NavigateTo(Uri url) {
			address = url;
			valueUri.Text = url.ToString();
			try {
				await webContent.EnsureCoreWebView2Async();
				if (!disposed) {
					webContent.CoreWebView2.Navigate(url.AbsoluteUri);
				}
			} catch (Exception err) {
				if (disposed) {
					return;
				}
				dbg.Error(err);
				webContent.Visibility = Visibility.Collapsed;
				problem.Text = err is WebView2RuntimeNotFoundException
					? "Showing web pages here needs the Microsoft Edge WebView2 Runtime, which this PC doesn't have. Use Open in browser instead."
					: "The page can't be shown here: " + err.Message + " Use Open in browser instead.";
				problem.Visibility = Visibility.Visible;
			}
		}

		/// <summary>Opens a page in the user's own browser. The address comes from a device, so only web addresses are opened.</summary>
		public static void OpenInBrowser(Uri url) {
			if (url == null || !url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps)) {
				return;
			}
			try {
				Process.Start(new ProcessStartInfo(url.AbsoluteUri) { UseShellExecute = true });
			} catch (Exception err) {
				dbg.Error(err);
			}
		}

		void ShowState() {
			if (disposed || webContent.CoreWebView2 == null) {
				return;
			}
			valueUri.Text = webContent.Source != null ? webContent.Source.ToString() : "";
			navigateLeft.IsEnabled = webContent.CanGoBack;
			navigateRight.IsEnabled = webContent.CanGoForward;
			reload.IsEnabled = true;
		}

		public void Dispose() {
			disposed = true;
			webContent.Dispose();
		}
	}
}
