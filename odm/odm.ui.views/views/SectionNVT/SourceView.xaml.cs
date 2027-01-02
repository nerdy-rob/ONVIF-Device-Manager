using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Windows.Threading;
using onvif.utils;
using odm.core;
using onvif.services;
using Microsoft.FSharp.Control;
using odm.ui.core;
using utils;
using Microsoft.FSharp.Core;
using System.Reactive.Disposables;
using odm.ui.links;
using Prism.Events;
using System.Reactive.Linq;
using Unity;
using odm.ui.controls;

namespace odm.ui.views.SectionNVT {
	/// <summary>
	/// Interaction logic for SourceView.xaml
	/// </summary>
	public partial class SourceView : UserControl, IDisposable {
		#region Loader
		public static FSharpAsync<SourceViewArgs> Load(ChannelDescription channelDescr,
														Capabilities capabilities,
														INvtSession nvtSession,
														OdmSession odmsession,
														string prof = null) {
			SourceViewArgs args = new SourceViewArgs();
			args.nvtSession = nvtSession;
			args.odmSession = odmsession;
			args.capabilities = capabilities;
			args.channelDescr = channelDescr;
			args.selectedProfileToken = prof;

			return Apm.Iterate(LoadImpl(args)).Select(f => { return args; });
		}
		static IEnumerable<FSharpAsync<Unit>> LoadImpl(SourceViewArgs args) {
			yield return args.nvtSession.GetProfiles().Select(pr => {
				args.selectedProfile = ChooseProfile(pr, args.channelDescr.videoSource.token, args.selectedProfileToken);
				args.selectedProfileToken = args.selectedProfile == null ? null : args.selectedProfile.token;
				return (Unit)null;
			});
		}

		/// <summary>
		/// The profile to open a video source with: the one asked for, or else the first with a video
		/// stream. Some cameras list a profile without one first, which leaves no live video to open.
		/// </summary>
		public static Profile ChooseProfile(IEnumerable<Profile> profiles, string videoSource, string wanted) {
			var ofSource = (profiles ?? Enumerable.Empty<Profile>())
				.Where(p => p != null && p.videoSourceConfiguration != null && p.videoSourceConfiguration.sourceToken == videoSource)
				.ToList();
			if (wanted != null) {
				return ofSource.FirstOrDefault(p => p.token == wanted);
			}
			return ofSource.FirstOrDefault(p => p.videoEncoderConfiguration != null) ?? ofSource.FirstOrDefault();
		}
		#endregion Loader
		public SourceView(IUnityContainer container) {
			InitializeComponent();

			this.container = container;
		}

		CompositeDisposable disposables = new CompositeDisposable();
		List<ButtonBase> Buttons = new List<ButtonBase>();
		IEventAggregator eventAggregator;
		IUnityContainer container;
		VideoInfo dataProcInfo;
		LinkButtonSwitch btnSwitch;

		public void Init(SourceViewArgs args) {
			eventAggregator = container.Resolve<IEventAggregator>();

			btnSwitch = new LinkButtonSwitch(eventAggregator);
			btnSwitch.ClearSelection = () => {
				buttonsList.UnselectAll();
			};

			disposables.Add(Observable.FromEventPattern(buttonsList, "SelectionChanged")
				.Subscribe(e => {
					btnSwitch.SelectedButton = (ButtonBase)buttonsList.SelectedItem;
				}));
			disposables.Add(btnSwitch);

			dataProcInfo = new VideoInfo();

			GetSnapshot(args);

			if (args.selectedProfile == null) {
				log.WriteInfo("Selected profile == null");
				CreateEmergencyButtons(args);
			} else {
				dataProcInfo.ChanToken = args.channelDescr.videoSource.token;

				LoadButtons(args);
				InitCopyButtons(args);
				disposables.Add(Observable.FromEventPattern(vsFrame, "MouseDown").Subscribe(ev => { GetSnapshot(args); }));
			}
			buttonsList.ItemsSource = Buttons;


		}
		void GetSnapshot(SourceViewArgs args) {
			//without a picture the frame shows a symbol, and its tooltip says why
			vsSnapshot.Source = null;

			vsFrame.CreateBinding(Image.ToolTipProperty, LocalSnapshot.instance, x => x.loading);

			if (AppDefaults.visualSettings.Snapshot_IsEnabled) {
				disposables.Add(args.odmSession.GetSnapshot(args.selectedProfileToken)
					.ObserveOnCurrentDispatcher()
					.Subscribe(imgStream => {
						try {
							BitmapImage bitmap = new BitmapImage();
							bitmap.BeginInit();
							bitmap.CacheOption = BitmapCacheOption.OnLoad;
							bitmap.StreamSource = imgStream;
							bitmap.EndInit();
							vsSnapshot.Source = bitmap;
							vsFrame.CreateBinding(Image.ToolTipProperty, LocalSnapshot.instance, x => x.snapshot);
						} catch (Exception err) {
							dbg.Error(err);
							vsSnapshot.Source = null;
							vsFrame.CreateBinding(Image.ToolTipProperty, LocalSnapshot.instance, x => x.imagecorrupt);
						}
					}, err => {
						dbg.Error(err);
						vsSnapshot.Source = null;
						vsFrame.CreateBinding(Image.ToolTipProperty, LocalSnapshot.instance, x => x.imageloadingerror);
					}));
			} else {
				vsSnapshot.Source = null;
				vsFrame.CreateBinding(Image.ToolTipProperty, LocalSnapshot.instance, x => x.disabled);
			}
		}
		void InitCopyButtons(SourceViewArgs args) {
			copyPanel.Visibility = Visibility.Visible;
			if (args.selectedProfile.videoEncoderConfiguration != null) {
				copyStream.Visibility = Visibility.Visible;
				copyStream.Click += (s, e) => Copy(copyStream, args.nvtSession.GetStreamUri(new StreamSetup() {
					stream = StreamType.rtpUnicast,
					transport = new Transport() { protocol = AppDefaults.visualSettings.Transport_Type }
				}, args.selectedProfile.token), null);
			}
			var media = args.capabilities.media;
			copySnapshot.Click += (s, e) => Copy(copySnapshot, args.nvtSession.GetSnapshotUri(args.selectedProfile.token), media == null ? null : media.xAddr);
		}
		/// <summary>Asks the camera for an address and copies it. The button says how it went.</summary>
		void Copy(Button button, FSharpAsync<MediaUri> request, string service) {
			//(not disabled while it is busy, because the grey text would be hard to read)
			if (!button.IsHitTestVisible) {
				return;
			}
			var caption = button.Content;
			Action<string> finish = result => {
				button.Content = result;
				var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
				timer.Tick += (s, e) => {
					timer.Stop();
					button.Content = caption;
					button.IsHitTestVisible = true;
				};
				timer.Start();
			};
			button.IsHitTestVisible = false;
			disposables.Add(request
				.ObserveOnCurrentDispatcher()
				.Subscribe(answer => {
					var address = CameraAddress.ToCopy(answer == null ? null : answer.uri, service);
					if (address == null) {
						finish("The camera gave no address");
						return;
					}
					try {
						Clipboard.SetDataObject(address, true);
						finish("Copied");
					} catch (Exception err) {
						//another program can keep the clipboard to itself
						dbg.Error(err);
						finish("The clipboard is in use");
					}
				}, err => {
					dbg.Error(err);
					finish("The camera gave no address");
				}));
		}
		void CreateEmergencyButtons(SourceViewArgs args) {
			var curAccount = DeviceLogins.ForSession(args.nvtSession);
			//Name = "No profile available. Video source name: " + profToken;
			////Snapshot = doGetImageSourceFromResource("odm-ui-views", "images/snapshot.png");
			//Snapshot = Resources.snapshot.ToBitmapSource();
			//snapshotToolTip = "No image available";
			Buttons.Add(new ProfilesButton(container.Resolve<IEventAggregator>(), args.nvtSession, args.channelDescr.videoSource.token, null, curAccount, dataProcInfo));
		}
		void LoadButtons(SourceViewArgs args) {
			var curAccount = DeviceLogins.ForSession(args.nvtSession);
			var vsToken = args.channelDescr.videoSource.token;

			if (args.selectedProfile.videoEncoderConfiguration != null) {
				Buttons.Add(new LiveVideoButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));
				Buttons.Add(new VideoStreamingButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));
			}

			var imgCaps = args.capabilities.imaging;
			if (imgCaps != null && !String.IsNullOrEmpty(imgCaps.xAddr)) {
				Buttons.Add(new ImagingButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));
			}

			if (args.selectedProfile.videoAnalyticsConfiguration != null && args.capabilities.analytics != null && args.capabilities.analytics.analyticsModuleSupport)
				Buttons.Add(new AnalyticsButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));
			if (args.selectedProfile.videoAnalyticsConfiguration != null && args.capabilities.analytics != null && args.capabilities.analytics.ruleSupport)
				Buttons.Add(new RulesButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));
			if (args.selectedProfile.metadataConfiguration != null)
				Buttons.Add(new MetadataButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));

			if (args.selectedProfile.videoEncoderConfiguration != null) {
				if (args.selectedProfile.ptzConfiguration != null)
					Buttons.Add(new PTZButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));
			}
			Buttons.Add(new ProfilesButton(container.Resolve<IEventAggregator>(), args.nvtSession, vsToken, args.selectedProfile, curAccount, dataProcInfo));

			//Buttons.Add(new UITestButton(container.Resolve<IEventAggregator>(), args.nvtSession, videoSource.token, profile, curAccount, dataProcInfo));
		}

		public void Dispose() {
			disposables.Dispose();
		}
	}

	public class SourceViewArgs {
		public String selectedProfileToken { get; set; }
		public Profile selectedProfile { get; set; }
		public INvtSession nvtSession { get; set; }
		public OdmSession odmSession { get; set; }
		public Capabilities capabilities { get; set; }
		public ChannelDescription channelDescr { get; set; }
	}
}
