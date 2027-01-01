using System;
using System.Collections.Generic;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Threading;
using Unity;
using Unity.Injection;
using Unity.Lifetime;
using Unity.Resolution;
using utils;
using System.Windows.Media;

namespace odm.ui.activities {
	public class ModalDialogContext:IUnityContainer, IDisposable {
		readonly IUnityContainer container = new UnityContainer();
		//protected Dispatcher dispatcher;
		//protected ModalDialogView dialog = new ModalDialogView();
		protected CompositeDisposable disposables = new CompositeDisposable();

		public ModalDialogContext(string title = null) {
			var activeView = new SerialDisposable();
			ModalDialogView dialog = null;// new ModalDialogView();
			var dispatcher = Application.Current.Dispatcher;
			//var dispatcher = dialog.Dispatcher;
			dispatcher.BeginInvoke(() => {
				dialog = new ModalDialogView();
				if (!disposables.IsDisposed) {
					disposables.Add(
						Disposable.Create(
							() => dispatcher.BeginInvoke(
								()=>dialog.Close()
							)
						)
					);
					dialog.Header = title;
					dialog.Owner = Application.Current.MainWindow;
					dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
					dialog.SizeToContent = SizeToContent.WidthAndHeight;
					dialog.ShowInTaskbar = false;
					dialog.ShowDialog();
					activeView.Dispose();
				}
			});
			var presenter = ViewPresenter.Create(view => {
				var disp = new CompositeDisposable();
				activeView.Disposable = disp;
				dispatcher.BeginInvoke(()=>{
					dbg.Assert(dialog != null);
					if (!disp.IsDisposed) {
						dbg.Assert(dialog.Content == null);
						dialog.Content = view;
						var header = NavigationContext.GetTitle(view);
						dialog.Header = header ?? title;
						disp.Add( Disposable.Create(() => {
							dispatcher.BeginInvoke(() => {
								dbg.Assert(dialog.Content == view);
								dialog.Header = title;
								dialog.Content = null;
								var d = view as IDisposable;
								if (d != null) {
									d.Dispose();
								}
							});
						}));
					}
				});
				return disp;
			});
			container.RegisterInstance<IViewPresenter>(presenter);
		}

		#region IUnityContainer implementation
		public IUnityContainer Parent {
			get { return container.Parent; }
		}

		public IEnumerable<IContainerRegistration> Registrations {
			get { return container.Registrations; }
		}

		public IUnityContainer CreateChildContainer() {
			return container.CreateChildContainer();
		}

		public IUnityContainer RegisterType(Type registeredType, Type mappedToType, string name, ITypeLifetimeManager lifetimeManager, params InjectionMember[] injectionMembers) {
			return container.RegisterType(registeredType, mappedToType, name, lifetimeManager, injectionMembers);
		}

		public IUnityContainer RegisterInstance(Type type, string name, object instance, IInstanceLifetimeManager lifetimeManager) {
			return container.RegisterInstance(type, name, instance, lifetimeManager);
		}

		public IUnityContainer RegisterFactory(Type type, string name, Func<IUnityContainer, Type, string, object> factory, IFactoryLifetimeManager lifetimeManager) {
			return container.RegisterFactory(type, name, factory, lifetimeManager);
		}

		public bool IsRegistered(Type type, string name) {
			return container.IsRegistered(type, name);
		}

		public object Resolve(Type type, string name, params ResolverOverride[] overrides) {
			return container.Resolve(type, name, overrides);
		}

		public object BuildUp(Type type, object existing, string name, params ResolverOverride[] overrides) {
			return container.BuildUp(type, existing, name, overrides);
		}

		#endregion

		public void Dispose() {
			disposables.Dispose();
			container.Dispose();
		}
	}
	
}
