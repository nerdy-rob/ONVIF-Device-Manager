using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Reactive.Disposables;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml;

using Microsoft.FSharp.Control;
using Microsoft.Practices.Prism.Commands;
using Microsoft.Practices.Unity;

using odm.core;
using odm.infra;
using odm.player;
using odm.ui.controls;
using odm.ui.core;
using odm.ui.views;
using onvif.services;
using utils;
using System.ComponentModel;
using System.Threading.Tasks;

namespace odm.ui.activities {
	/// <summary>
	/// Interaction logic for MetadataSettingsView.xaml
	/// </summary>
	public partial class MetadataSettingsView : UserControl, INotifyPropertyChanged, IDisposable, IPlaybackController {

		#region Activity definition
		public static FSharpAsync<Result> Show(IUnityContainer container, Model model) {
			return container.StartViewActivity<Result>(context => {
				var view = new MetadataSettingsView(model, context);
				var presenter = container.Resolve<IViewPresenter>();
				presenter.ShowView(view);
			});
		}
		#endregion

		//private CompositeDisposable disposables = new CompositeDisposable();  
		public LocalMetadata strings { get { return LocalMetadata.instance; } }
		public SaveCancelStrings SaveCanel { get { return SaveCancelStrings.instance; } }
		public CompositeDisposable subscription = new CompositeDisposable();
		public IVideoInfo VideoInfo { get; protected set; }
		Profile profile;

		private CompositeDisposable disposables = new CompositeDisposable();

		Model model;
		
		Dictionary<string, string> namespaces = new Dictionary<string, string>();
		private bool TryAddExploredNamespace(string prefix, string ns) {
			string existingNs;
			if(namespaces.TryGetValue(prefix, out existingNs)){
				return existingNs==ns;
			}
			namespaces.Add(prefix, ns);
			return true;
		}
		private void ExploreNamespaces(IEnumerable<XmlElement> xmlElements){
			foreach (var e in xmlElements) {
				var ns = e.NamespaceURI;
				if (!String.IsNullOrEmpty(ns)) {
					var prefix = e.Prefix;
					if (String.IsNullOrEmpty(prefix)) {
						prefix = e.GetPrefixOfNamespace(ns);
						if (String.IsNullOrEmpty(prefix)) {
							prefix = "ns";
						}
					}
					var i = 0;
					var prefixBase = prefix;
					while (!TryAddExploredNamespace(prefix,ns)) {
						prefix = prefixBase + i++;
					}
				}
				if(e.ChildNodes!=null){
					ExploreNamespaces(
						e.ChildNodes
							.OfType<XmlNode>()
							.Where(x=>x.NodeType == XmlNodeType.Element)
							.OfType<XmlElement>()
					);
				}
			}
		}

		private void Init(Model model) {
			this.DataContext = model;
			this.model = model;
			if (model.topicSet != null && model.topicSet.Any != null) {
				ExploreNamespaces(model.topicSet.Any);
			}
			
			InitializeComponent();
			root.Children.Remove(streamSettings);
			page.SetSettings(streamSettings);

			ExpressionArguments args = new ExpressionArguments(
				model.messageContentFilterDialects, model.messageContentFilters,
				model.topicExpressionDialects, model.topicExpressionFilters, model.topicSet, namespaces);
			expressionFilters.Init(args);

			//commands
			OnCompleted += () => {
				disposables.Dispose();
				subscription.Dispose();
			};
			ApplyCmd = new DelegateCommand(
				() => {
					FillModel();
					Success(new Result.Apply(model)); 
				},() => true
			);

			//Start meta stream
			profile = activityContext.container.Resolve<Profile>();
			dispatch = Dispatcher.CurrentDispatcher;

			VideoInfo = activityContext.container.Resolve<IVideoInfo>();
			VideoInfo.Resolution = new Size(800, 600);
			Reload(activityContext.container.Resolve<INvtSession>());

			includeAnalitycs.CreateBinding(CheckBox.IsCheckedProperty, model, x => x.includeAnalitycs, (m, v) => { m.includeAnalitycs = v; });
			includePtzPosition.CreateBinding(CheckBox.IsCheckedProperty, model, x => x.includePtzPosition, (m, v) => { m.includePtzPosition = v; });
			includePtzStatus.CreateBinding(CheckBox.IsCheckedProperty, model, x => x.includePtzStatus, (m, v) => { m.includePtzStatus = v; });
			expressionFilters.CreateBinding(ExpressionFilterControl.IsIncludeEventsProperty, model, x => { return x.includeEvents; }, (m, v) => { m.includeEvents = v; });
			//includeEvents.CreateBinding(CheckBox.IsCheckedProperty, model, x => x.includeEvents, (m, v) => { m.includeEvents = v; });

			includePtzPosition.CreateBinding(CheckBox.VisibilityProperty, model, x => x.isPtzPositionSupported ? Visibility.Visible : Visibility.Collapsed);
			includePtzStatus.CreateBinding(CheckBox.VisibilityProperty, model, x => x.isPtzStatusSupported ? Visibility.Visible : Visibility.Collapsed);
		}

		void FillModel() {
			List<MessageContentFilter> contArr = new List<MessageContentFilter>();
			List<TopicExpressionFilter> topicArr = new List<TopicExpressionFilter>();

			expressionFilters.filtersList.Where(f => f.FilterType == FilterExpression.ftype.CONTENT).ForEach(filtr => {
				contArr.Add(new MessageContentFilter() { dialect = filtr.Dialect, expression = filtr.Value, namespaces = filtr.Namespaces });
			});
			expressionFilters.filtersList.Where(f => f.FilterType == FilterExpression.ftype.TOPIC).ForEach(filtr => {
				topicArr.Add(new TopicExpressionFilter() { dialect = filtr.Dialect, expression = filtr.Value, namespaces = filtr.Namespaces });
			});

			model.messageContentFilters = contArr.ToArray();
			model.topicExpressionFilters = topicArr.ToArray();
		}

		public Dispatcher dispatch { get; private set; }
		public string MetaPath {
			get {
				return AppDefaults.MetadataFolderPath;
			}
		}

		public DelegateCommand ApplyCmd {
			get { return (DelegateCommand)GetValue(ApplyCmdProperty); }
			set { SetValue(ApplyCmdProperty, value); }
		}
		public static readonly DependencyProperty ApplyCmdProperty =
			DependencyProperty.Register("ApplyCmd", typeof(DelegateCommand), typeof(MetadataSettingsView));

		void Reload(INvtSession session) {
			var vs = AppDefaults.visualSettings;

			StreamSetup strSetup = new StreamSetup() {
				stream = StreamType.rtpUnicast,
				transport = new Transport(){
					protocol = vs.Transport_Type,
					tunnel = null
				}
			};

			//TODO: provide a way of cancelation
			//try {
			//	var streamInfo = await session.GetStreamUri(strSetup, profile.token);
			//	VideoInfo.MediaUri = streamInfo.uri;
			//	VideoStartup(VideoInfo);
			//} catch (Exception err) {
			//	dbg.Error(err);
			//	throw;
			//}

			subscription.Add(
				session.GetStreamUri(strSetup, profile.token)
				.ObserveOnCurrentDispatcher()
				.Subscribe(
					uri => {
						VideoInfo.MediaUri = uri.uri;
						VideoStartup(VideoInfo);
					}, 
					err => {
						dbg.Error(err);
						page.ShowError(err.Message);
					}
				)
			);
		}

		IPlayer playerEngine;
		IPlaybackSession playbackSession;
		void VideoStartup(IVideoInfo iVideo) {
			playerEngine = new HostedPlayer();
			
			var account = DeviceLogins.ForContainer(activityContext.container);
			UserNameToken usToken = null;
			if (!account.IsAnonymous) {
				usToken = new UserNameToken(account.Name, account.Password);
			}
			var capture = AppDefaults.visualSettings.EventsCollect_IsEnabled ? new MetadataCapture(AppDefaults.MetadataFolderPath) : null;
			var feed = new MetadataFeed(capture);
			disposables.Add(feed);
			disposables.Add(page.Show(feed));
			playerEngine.SetMetadataReciever(feed.CreateReceiver());
			var vs = AppDefaults.visualSettings;
			MediaStreamInfo.Transport medtranp = MediaStreamInfo.Transport.Tcp;
			switch(vs.Transport_Type){
				case TransportProtocol.http:
					medtranp = MediaStreamInfo.Transport.Http;
					break;
				case TransportProtocol.rtsp:
					medtranp = MediaStreamInfo.Transport.Tcp;
					break;
				case TransportProtocol.tcp:
					medtranp = MediaStreamInfo.Transport.Tcp;
					break;
				case TransportProtocol.udp:
					medtranp = MediaStreamInfo.Transport.Udp;
					break;
			}
			
			MediaStreamInfo mstreamInfo = new MediaStreamInfo(iVideo.MediaUri, medtranp, usToken);
			playerEngine.Play(mstreamInfo, this);

			disposables.Add(playerEngine);
		}
		public void Dispose() {
			Cancel();
		}

		public void Shutdown() {
		}

		public new bool Initialized(IPlaybackSession playbackSession) {
			this.playbackSession = playbackSession;
			return true;
		}


		public event PropertyChangedEventHandler PropertyChanged;
	}
}
