using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace odm.ui {
	public enum ThemeChoice {
		System,
		Light,
		Dark
	}

	/// <summary>
	/// Switches between the light and the dark colours. The light ones are part of the application resources;
	/// for dark, a dictionary with the same keys is laid over them.
	/// </summary>
	public static class AppTheme {
		static readonly Uri darkUri = new Uri("pack://application:,,,/themes/origin/BrushesDark.xaml");
		static ResourceDictionary dark;
		static ThemeChoice choice;

		public static bool IsDark { get; private set; }

		/// <summary>Applies the saved choice and follows Windows from then on.</summary>
		public static void Init() {
			EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, a) => ColourTitleBar((Window)s)));
			SystemEvents.UserPreferenceChanged += (s, a) => {
				if (choice == ThemeChoice.System && a.Category == UserPreferenceCategory.General) {
					Application.Current.Dispatcher.BeginInvoke(new Action(() => Apply(choice)));
				}
			};
			Apply(AppDefaults.visualSettings.Theme);
		}

		public static void Apply(ThemeChoice newChoice) {
			choice = newChoice;
			var wantDark = choice == ThemeChoice.Dark || (choice == ThemeChoice.System && WindowsUsesDark());
			if (wantDark == IsDark) {
				return;
			}
			IsDark = wantDark;
			var dictionaries = Application.Current.Resources.MergedDictionaries;
			if (wantDark) {
				dark = dark ?? new ResourceDictionary { Source = darkUri };
				dictionaries.Add(dark);
			} else {
				dictionaries.Remove(dark);
			}
			foreach (Window window in Application.Current.Windows) {
				ColourTitleBar(window);
			}
		}

		/// <summary>A dark shade for text on the light theme, or its light counterpart on the dark one.</summary>
		public static Brush TextShade(byte r, byte g, byte b) {
			return new SolidColorBrush(IsDark
				? Color.FromRgb((byte)(160 + r), (byte)(160 + g), (byte)(160 + b))
				: Color.FromRgb(r, g, b));
		}

		static bool WindowsUsesDark() {
			try {
				var value = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
				return value is int && (int)value == 0;
			} catch (Exception) {
				return false;
			}
		}

		static void ColourTitleBar(Window window) {
			var handle = new WindowInteropHelper(window).Handle;
			if (handle == IntPtr.Zero) {
				return;
			}
			int value = IsDark ? 1 : 0;
			try {
				//(Windows versions without a dark title bar return an error, which is fine to ignore)
				DwmSetWindowAttribute(handle, UseImmersiveDarkMode, ref value, sizeof(int));
			} catch (DllNotFoundException) {
			}
		}

		const int UseImmersiveDarkMode = 20;

		[DllImport("dwmapi.dll")]
		static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
	}
}
