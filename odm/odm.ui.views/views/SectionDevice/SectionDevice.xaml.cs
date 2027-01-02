using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq.Expressions;
using System.Reactive.Disposables;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml;
using System.Xml.Xsl;
using Prism.Commands;
using Prism.Events;
using Unity;
using odm.controllers;
using odm.core;
using odm.ui.activities;
using odm.ui.controls;
using odm.ui.core;
using odm.ui.links;
using odm.ui.views;
using onvif.services;
using onvif.utils;
using utils;
using System.Windows.Controls;
using System.Reactive.Subjects;
using System.Reactive.Linq;
using System.Threading;
using Microsoft.FSharp.Control;
using Microsoft.FSharp.Core;

namespace odm.ui.views {
	/// <summary>
	/// Interaction logic for DeviceVew.xaml
	/// </summary>
	public partial class SectionDevice : UserControl, IDisposable {
		#region Loader
		public static FSharpAsync<DeviceViewArgs> Load(DeviceDescriptionHolder devHolder, NvtSessionFactory sessionFactory) {
			DeviceViewArgs args = new DeviceViewArgs();
			args.deviceIconUri = devHolder.DeviceIconUri;
			args.deviceModel = devHolder.DeviceModel;
			args.manufacturer = devHolder.Manufacturer;

			return Apm.Iterate(LoadImpl(devHolder, sessionFactory, args)).Select(f => { return args; });
		}
		static IEnumerable<FSharpAsync<Unit>> LoadImpl(DeviceDescriptionHolder devHolder, NvtSessionFactory sessionFactory, DeviceViewArgs args) {
			yield return sessionFactory.CreateSession(devHolder.Uris).Select(f => { args.nvtSession = f; return (Unit)null; });
			args.odmSession = new OdmSession(args.nvtSession);
			yield return args.nvtSession.GetAllCapabilities().Select(caps => { args.capabilities = caps; return (Unit)null; });
		}
		#endregion Loader

		public SectionDevice(IUnityContainer container) {
			this.container = container;
			dispatch = Dispatcher.CurrentDispatcher;

			InitializeComponent();
		}

		#region local_vars
		Dispatcher dispatch;
		CompositeDisposable disposables = new CompositeDisposable();
		IEventAggregator eventAggregator;
		IUnityContainer container;
		OdmSession odmSession;
		List<ButtonBase> Buttons = new List<ButtonBase>();

		LinkButtonSwitch btnSwitch;
		#endregion local_vars

		public void Init(DeviceViewArgs args) {
			eventAggregator = container.Resolve<IEventAggregator>();
			filtersList = new ObservableCollection<FilterExpression>();

			btnSwitch = new LinkButtonSwitch(eventAggregator);
			btnSwitch.ClearSelection = () => {
				buttonsList.UnselectAll();
			};
			disposables.Add(Observable.FromEventPattern(buttonsList, "SelectionChanged")
			.Subscribe(e => {
				btnSwitch.SelectedButton = (ButtonBase)buttonsList.SelectedItem;
			}));
			disposables.Add(btnSwitch);

			var subcrtok = eventAggregator.GetEvent<AddEventsFilterClick>().Subscribe(arg => {
				dispatch.BeginInvoke(() => {
					ReSubscribe(args);
				});
			});
			disposables.Add(Disposable.Create(() => {
				eventAggregator.GetEvent<AddEventsFilterClick>().Unsubscribe(subcrtok);
			}));

			odmSession = new OdmSession(args.nvtSession);

			deviceModel.Text = args.deviceModel;
			manufacturer.Text = args.manufacturer;
			InitDeviceImage(args);
			LoadButtons(args);
			if (AppDefaults.visualSettings.EventsCollect_IsEnabled) {
				events.Capture = new MetadataCapture(AppDefaults.MetadataFolderPath, "events-" + args.nvtSession.deviceUri.DnsSafeHost);
			}
			EventsSubscription(args);
		}
		#region Events
		public ObservableCollection<FilterExpression> filtersList { get; set; }
		CompositeDisposable EventSubscriptions = new CompositeDisposable();
		readonly DeviceEvents events = new DeviceEvents();
		const string noEventService = "The device doesn't report an event service.";

		void ReSubscribe(DeviceViewArgs args) {
			if (EventSubscriptions != null && !EventSubscriptions.IsDisposed) {
				EventSubscriptions.Dispose();
				EventSubscriptions = new CompositeDisposable();
			}
			events.Restart();

			List<MessageContentFilter> contArray = new List<MessageContentFilter>();
			List<TopicExpressionFilter> topArray = new List<TopicExpressionFilter>();

			filtersList.ForEach(item => {
				if (item.FilterType == FilterExpression.ftype.CONTENT) {
					contArray.Add(new MessageContentFilter() { dialect = item.Dialect, expression = item.Value, namespaces = item.Namespaces });
				} else {
					topArray.Add(new TopicExpressionFilter() { dialect = item.Dialect, expression = item.Value, namespaces = item.Namespaces });
				}
			});

			switch (AppDefaults.visualSettings.Event_Subscription_Type) {
				case VisualSettings.EventType.ONLY_BASE:
				SubscribeBase(args.odmSession, contArray.ToArray(), topArray.ToArray());
				break;
				case VisualSettings.EventType.ONLY_PULL:
				SubscribePullPoint(args.odmSession, contArray.ToArray(), topArray.ToArray());
				break;
				case VisualSettings.EventType.TRY_PULL:
				if (args.capabilities.events != null) {
					if (args.capabilities.events.wsPullPointSupport == true) {
						SubscribePullPoint(args.odmSession, contArray.ToArray(), topArray.ToArray());
					} else {
						//some cameras have pull points without reporting them here
						SubscribePullPoint(args.odmSession, contArray.ToArray(), topArray.ToArray(), pullError =>
							SubscribeBase(args.odmSession, contArray.ToArray(), topArray.ToArray(), baseError =>
								events.Fail("PullPoint: " + pullError.Message + "\nBase subscription: " + baseError.Message)));
					}
				} else {
					events.Fail(noEventService);
				}
				break;
			}
		}
		void SubscribePullPoint(OdmSession facade, MessageContentFilter[] contArray, TopicExpressionFilter[] topArray, Action<Exception> onError = null) {
			Listen(facade.GetPullPointEvents(topArray, contArray), onError);
		}
		void SubscribeBase(OdmSession facade, MessageContentFilter[] contArray, TopicExpressionFilter[] topArray, Action<Exception> onError = null) {
			Listen(facade.GetBaseEvents(AppDefaults.visualSettings.Base_Subscription_Port, topArray, contArray), onError);
		}
		void Listen(IObservable<OnvifEvent> source, Action<Exception> onError) {
			var subscription = new SingleAssignmentDisposable();
			EventSubscriptions.Add(subscription);
			//what an older subscription still sends is left out
			Action<Action> show = action => dispatch.BeginInvoke(() => {
				if (!subscription.IsDisposed) {
					action();
				}
			});
			subscription.Disposable = source.Subscribe(
				onvifEvent => {
					try {
						var time = System.DateTime.UtcNow;
						var xml = DeviceEvents.ToDocument(onvifEvent.topic, onvifEvent.message);
						show(() => events.Add(xml, time));
					} catch (Exception err) {
						dbg.Error(err);
					}
				}, err => {
					dbg.Error(err);
					show(() => {
						if (onError != null) {
							onError(err);
						} else {
							events.Fail(err.Message);
						}
					});
				}
			);
		}
		void EventsSubscription(DeviceViewArgs args) {
			if (!AppDefaults.visualSettings.Events_IsEnabled) {
				return;
			}
			if (args.capabilities.events != null) {
				ReSubscribe(args);
			} else {
				events.Fail(noEventService);
			}
		}
		#endregion Events
		void InitDeviceImage(DeviceViewArgs args) {
			devImage.Source = odm.ui.Resources.loading_icon.ToBitmapSource();
			ImageSource imgsrc = odm.ui.Resources.onvif.ToBitmapSource();

			devImage.CreateBinding(Image.ToolTipProperty, LocalSnapshot.instance, s => s.loading);

			//"/odm;component/Resources/Images/onvif.png"
			//this.CreateBinding(ChannelViewModel.snapshotToolTipProperty, SnapshotTooltip, x => x.loading);

			if (args.deviceIconUri != null) {
				Uri uri = new Uri(args.nvtSession.deviceUri, args.deviceIconUri);
				disposables.Add(odmSession.DownloadStream(uri, null)
					.ObserveOnCurrentDispatcher()
					.Subscribe(imgStream => {
						try {
							BitmapImage bitmap = new BitmapImage();
							bitmap.BeginInit();
							bitmap.CacheOption = BitmapCacheOption.OnLoad;
							bitmap.StreamSource = imgStream;
							bitmap.EndInit();
							devImage.Source = bitmap;
							devImage.ToolTip = "";

						} catch (Exception err) {
							dbg.Error(err);
							devImage.Source = imgsrc;
							devImage.CreateBinding(Image.ToolTipProperty, LocalSnapshot.instance, s => s.imagecorrupt);
						}
					}, err => {
						dbg.Error(err.Message);
					}));
			} else {
				devImage.Source = imgsrc;
				devImage.ToolTip = "";
			}
		}
		void LoadButtons(DeviceViewArgs args) {
			try {
				var curAccount = DeviceLogins.ForSession(args.nvtSession);
				Buttons.Add(new IdentificationButton(eventAggregator, args.nvtSession, curAccount));
				Buttons.Add(new DateTimeButton(eventAggregator, args.nvtSession, curAccount));
				Buttons.Add(new MaintenanceButton(eventAggregator, args.nvtSession, curAccount, args.capabilities, args.deviceModel, args.manufacturer));
				var caps = args.capabilities;
				var devCaps = caps != null ? caps.device : null;

				if (devCaps != null) {
					Buttons.Add(new NetworkButton(eventAggregator, args.nvtSession, curAccount));
					Buttons.Add(new UserManagerButton(eventAggregator, args.nvtSession, curAccount, args.deviceModel, args.manufacturer));
					if (devCaps.security != null) {
						Buttons.Add(new SequrityButton(eventAggregator, args.nvtSession, curAccount));
					}
					var sysCaps = devCaps.system;
					if (sysCaps != null) {
						if (sysCaps.systemLogging) {
							SysLogDescriptor slogdescr = new SysLogDescriptor(new SysLogType(SystemLogType.system), null, "");
							Buttons.Add(new SystemLogButton(eventAggregator, args.nvtSession, curAccount, slogdescr));
						}
					}
					var ioCaps = devCaps.io;
					if (ioCaps != null){
						var hasRelays = ioCaps.relayOutputsSpecified && ioCaps.relayOutputs > 0;
						var hasInputs = ioCaps.inputConnectorsSpecified && ioCaps.inputConnectors > 0;
						if (hasRelays || hasInputs) {
							Buttons.Add(new DigitalIOButton(eventAggregator, args.nvtSession, curAccount));
						}
					}
				}

				if (caps.actionEngine != null) {
					Buttons.Add(new ActionsButton(eventAggregator, args.nvtSession, curAccount));
					Buttons.Add(new ActionTriggersButton(eventAggregator, args.nvtSession, curAccount));
				}

				Buttons.Add(new WebPageButton(eventAggregator, args.nvtSession, curAccount));

				if (AppDefaults.visualSettings.Events_IsEnabled) {
					Buttons.Add(new DeviceEventsButton(eventAggregator, filtersList, events, args.nvtSession, curAccount));
				}

				if (caps.extension != null && caps.extension.receiver != null)
					Buttons.Add(new ReceiversButton(eventAggregator, args.nvtSession, curAccount));

				//Buttons.Add(new XMLExplorerButton(eventAggregator, session, curAccount));
			} catch (Exception err) {
				dbg.Error(err);
			}

			buttonsList.ItemsSource = Buttons;
		}

		public void Dispose() {
			disposables.Dispose();
			EventSubscriptions.Dispose();
			events.Dispose();
		}
	}
	public class DeviceViewArgs {
		public INvtSession nvtSession { get; set; }
		public OdmSession odmSession { get; set; }
		public Capabilities capabilities { get; set; }
		public string deviceIconUri { get; set; }
		public string deviceModel { get; set; }
		public string manufacturer { get; set; }
	}
}
