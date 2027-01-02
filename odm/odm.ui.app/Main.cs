using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using utils;

namespace odm.ui {
	public partial class App {

		/// <summary>
		/// For finding faults: writes the app's own log, and what goes wrong in its bindings, to this folder.
		/// </summary>
		static void TraceToFiles(string folder) {
			if (String.IsNullOrEmpty(folder)) {
				return;
			}
			Trace.AutoFlush = true;
			Trace.Listeners.Add(new TextWriterTraceListener(Path.Combine(folder, "trace.log")));
			PresentationTraceSources.Refresh();
			PresentationTraceSources.DataBindingSource.Listeners.Add(new TextWriterTraceListener(Path.Combine(folder, "binding.log")));
			PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
		}

		/// <summary>
		/// Application Entry Point.
		/// </summary>
		[STAThreadAttribute]
		public static void Main() {
			TraceToFiles(Environment.GetEnvironmentVariable("ONVIFLENS_TRACE"));
			Bootstrapper.CreateConsoleForTracing();

            log.WriteInfo(string.Format("\n== Program started at {0} ==\n", DateTime.Now));
			//cameras may name an older text encoding in their answers
			Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
			ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
			ServicePointManager.Expect100Continue = false;
			Bootstrapper.ScanSpecialFolders();
			odm.ui.App app = new odm.ui.App();
			app.InitializeComponent();
			app.Run();
		}
	}
}
