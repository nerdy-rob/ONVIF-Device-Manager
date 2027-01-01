using System.Windows;
using Prism.Ioc;
using Prism.Modularity;
using Prism.Unity;
using plugin_manager;

namespace odm.ui {
	class OdmBootstrapper : PrismBootstrapper {
		protected override DependencyObject CreateShell() {
			var mainWnd = new MainWindow();
			mainWnd.Init(new MainWindowViewModel());
			return mainWnd;
		}

		protected override void RegisterTypes(IContainerRegistry containerRegistry) {
			containerRegistry.RegisterInstance<IVideoSettingsView>(new DefaultVideoSettingsView());
		}

		protected override void InitializeShell(DependencyObject shell) {
			var wnd = (MainWindow)shell;
			App.Current.MainWindow = wnd;
			wnd.Show();
		}

		protected override void ConfigureModuleCatalog(IModuleCatalog moduleCatalog) {
			moduleCatalog.AddModule<MainModule>();
		}

		protected override void OnInitialized() {
			//the window is already shown, before the modules are started
		}
	}
}
