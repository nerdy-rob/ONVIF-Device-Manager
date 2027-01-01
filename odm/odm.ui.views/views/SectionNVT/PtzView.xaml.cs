using System;
using System.Reactive.Disposables;
using System.Windows;
using System.Windows.Controls;
using Microsoft.FSharp.Control;
using Microsoft.FSharp.Core;
using Microsoft.Practices.Unity;
using odm.ui.viewModels;
using odm.ui.core;
using odm.player;
using utils;
using odm.ui.controls;
using Microsoft.Practices.Prism.Commands;
using onvif.services;
using System.ComponentModel;
using System.Windows.Threading;
using System.Collections.ObjectModel;
using odm.core;
using odm.infra;
using System.Windows.Controls.Primitives;
using System.Linq;
using odm.onvif;

namespace odm.ui.activities {
	/// <summary>
	/// Interaction logic for PTZView.xaml
	/// </summary>
	public partial class PtzView : UserControl, IDisposable, IPlaybackController, INotifyPropertyChanged {
		#region Activity definition

		public static FSharpAsync<Result> Show(IUnityContainer container, Model model) {
			return container.StartViewActivity<Result>(context => {
				var view = new PtzView(model, context);
				var presenter = container.Resolve<IViewPresenter>();
				presenter.ShowView(view);
			});
		}

		#endregion

		enum PTZMoveModes {
			Absolute,
			Relative,
			Continuous
		}

		Model model;
		PTZMoveModes moveMode = (PTZMoveModes)(-1);
		//ObservableCollection<PTZNode> Nodes;
		public ObservableCollection<PTZPreset> Presets { get; private set; }

		public readonly Dispatcher dispatch = Dispatcher.CurrentDispatcher;
		private CompositeDisposable disposables = new CompositeDisposable();
		public CompositeDisposable subscription = new CompositeDisposable();
		public INvtSession CurrentSession;
		public Account CurrentAccount;
		public String ChannelToken;
		public string profileToken;
		PtzVec<RelMov> relMov;
		PtzVec<ContMov> contMov;
		PtzVec<AbsMov> absMov;

		void SetMoveMode(PTZMoveModes mode) {
			moveMode = mode;
			tglbtnContinuousMove.IsChecked = mode == PTZMoveModes.Continuous;
			tglbtnRelativeMove.IsChecked = mode == PTZMoveModes.Relative;
			tglbtnAbsoluteMove.IsChecked = mode == PTZMoveModes.Absolute;
			continuousMovePanel.Visibility = Show(mode == PTZMoveModes.Continuous);
			relativeMovePanel.Visibility = Show(mode == PTZMoveModes.Relative);
			absoluteMovePanel.Visibility = Show(mode == PTZMoveModes.Absolute);

			Func<PtzAxis, bool> can = ax =>
				mode == PTZMoveModes.Continuous ? contMov[ax] != null :
				mode == PTZMoveModes.Relative ? relMov[ax] != null : false;
			btnLeft.IsEnabled = btnRight.IsEnabled = can(PtzAxis.pan);
			btnUp.IsEnabled = btnDown.IsEnabled = can(PtzAxis.tilt);
			btnZoomIn.IsEnabled = btnZoomOut.IsEnabled = can(PtzAxis.zoom);
		}

		static Visibility Show(bool visible) {
			return visible ? Visibility.Visible : Visibility.Collapsed;
		}

		void PlaceControls() {
			bool wide = ActualWidth >= 640;
			DockPanel.SetDock(controls, wide ? Dock.Right : Dock.Bottom);
			controls.Width = wide ? 380 : double.NaN;
			controls.MaxHeight = wide ? double.PositiveInfinity : Math.Max(160, ActualHeight * 0.6);
			controls.BorderThickness = wide ? new Thickness(1, 0, 0, 0) : new Thickness(0, 1, 0, 0);
		}

		private void Init(Model model) {
			this.model = model;

			OnCompleted += () => {
				//don't leave the camera moving
				if (panTiltMoving) {
					HoldPanTilt(null);
				}
				if (zoomMoving) {
					HoldZoom(null);
				}
				disposables.Dispose();
				subscription.Dispose();
			};
			this.DataContext = this;
			InitializeComponent();

			Presets = new ObservableCollection<PTZPreset>();

			var ptzInfo = activityContext.container.Resolve<IPtzInfo>();
			CurrentSession = activityContext.container.Resolve<INvtSession>();
			profileToken = ptzInfo.ProfileToken;

			VideoStartup();

			InitData();
			BindData();
			SizeChanged += (s, e) => PlaceControls();

		}

		#region Spaces

		public struct PtzSpacesConfig {
			public Space2DDescription absPanTiltPosition;
			public Space1DDescription absZoomPosition;
			public Space2DDescription relPanTiltTranslation;
			public Space1DDescription relZoomTranslation;
			public Space2DDescription contPanTiltVelocity;
			public Space1DDescription contZoomVelocity;
			public Space1DDescription absRelPanTiltSpeed;
			public Space1DDescription absRelZoomSpeed;
			public static T GetDefaultSpace<T>(T[] supported, Func<T, string> getUri, string def) where T : class {
				if (supported == null || supported.Length == 0) {
					return null;
				}
				if (String.IsNullOrEmpty(def)) {
					//no default given: moves are sent without a space, so the camera's first one is the best guess
					return supported[0];
				}
				return supported.FirstOrDefault(s => getUri(s) == def);
			}
			public void Setup(PTZConfiguration config, PTZSpaces spaces) {
				absPanTiltPosition = GetDefaultSpace(
					spaces.absolutePanTiltPositionSpace, s => s.uri,
					config.defaultAbsolutePantTiltPositionSpace
				);

				absZoomPosition = GetDefaultSpace(
					spaces.absoluteZoomPositionSpace, s => s.uri,
					config.defaultAbsoluteZoomPositionSpace
				);

				relPanTiltTranslation = GetDefaultSpace(
					spaces.relativePanTiltTranslationSpace, s => s.uri,
					config.defaultRelativePanTiltTranslationSpace
				);

				relZoomTranslation = GetDefaultSpace(
					spaces.relativeZoomTranslationSpace, s => s.uri,
					config.defaultRelativeZoomTranslationSpace
				);

				contPanTiltVelocity = GetDefaultSpace(
					spaces.continuousPanTiltVelocitySpace, s => s.uri,
					config.defaultContinuousPanTiltVelocitySpace
				);

				contZoomVelocity = GetDefaultSpace(
					spaces.continuousZoomVelocitySpace, s => s.uri,
					config.defaultContinuousZoomVelocitySpace
				);

				absRelPanTiltSpeed = GetDefaultSpace(
					spaces.panTiltSpeedSpace, s => s.uri,
					config.IfNotNull(c => c.defaultPTZSpeed.IfNotNull(s => s.panTilt.IfNotNull(v => v.space)))
				);

				absRelZoomSpeed = GetDefaultSpace(
					spaces.zoomSpeedSpace, s => s.uri,
					config.IfNotNull(c => c.defaultPTZSpeed.IfNotNull(s => s.zoom.IfNotNull(v => v.space)))
				);
			}
		}
		PtzSpacesConfig ptzSpacesConfig;
		PTZConfiguration ptzConfig;
		#endregion Spaces

		void InitData() {
			//InitDefaultPTZSpaces();

			//Nodes.Clear();
			Presets.Clear();
			model.presets.ForEach(x => { Presets.Add(x); });
			valuePresetsList.ItemsSource = Presets;

			var node = model.node;
			if (node == null) {
				return;
			}
			var supportedPtzSpaces = node.supportedPTZSpaces;
			if (supportedPtzSpaces == null) {
				return;
			}
			ptzConfig = model.profile.ptzConfiguration;
			if (ptzConfig == null) {
				return;
			}
			ptzSpacesConfig.Setup(ptzConfig, supportedPtzSpaces);
		}
		
		void BindData() {
			relMov = Ptz.Vec(ax => RelMov.Setup(ax, this));
			contMov = Ptz.Vec(ax => ContMov.Setup(ax, this));
			absMov = Ptz.Vec(ax => AbsMov.Setup(ax, this));
			ShowPosition(model.status);
			var hasRelativeMovements = relMov.ToSeq().Any(x => x.value != null);
			var hasContinuousMovements = contMov.ToSeq().Any(x => x.value != null);
			var hasAbsoluteMovements = absMov.ToSeq().Any(x => x.value != null);

			tglbtnAbsoluteMove.Visibility = Show(hasAbsoluteMovements);
			tglbtnRelativeMove.Visibility = Show(hasRelativeMovements);
			tglbtnContinuousMove.Visibility = Show(hasContinuousMovements);
			captionNoMoves.Visibility = Show(!hasContinuousMovements && !hasRelativeMovements && !hasAbsoluteMovements);

			SetMoveMode(
				hasContinuousMovements ? PTZMoveModes.Continuous :
				hasRelativeMovements ? PTZMoveModes.Relative :
				hasAbsoluteMovements ? PTZMoveModes.Absolute : (PTZMoveModes)(-1)
			);

			tglbtnContinuousMove.Click += (s, e) => SetMoveMode(PTZMoveModes.Continuous);
			tglbtnRelativeMove.Click += (s, e) => SetMoveMode(PTZMoveModes.Relative);
			tglbtnAbsoluteMove.Click += (s, e) => {
				SetMoveMode(PTZMoveModes.Absolute);
				//the sliders start from where the camera is now
				Run(((IPtzAsync)CurrentSession).GetStatus(profileToken), ShowPosition);
			};

			panTiltCommands = new LatestOnly<Vector2D>((velocity, ended) => Send(velocity != null
				? CurrentSession.ContinuousMove(profileToken, new PTZSpeed() { panTilt = velocity }, null)
				: CurrentSession.Stop(profileToken, true, false), velocity == null, ended));
			zoomCommands = new LatestOnly<Vector1D>((velocity, ended) => Send(velocity != null
				? CurrentSession.ContinuousMove(profileToken, new PTZSpeed() { zoom = velocity }, null)
				: CurrentSession.Stop(profileToken, false, true), velocity == null, ended));

			BindPanTilt(btnUp, 0, 1);
			BindPanTilt(btnDown, 0, -1);
			BindPanTilt(btnLeft, -1, 0);
			BindPanTilt(btnRight, 1, 0);
			BindZoom(btnZoomIn, 1);
			BindZoom(btnZoomOut, -1);

			btnAbsMove.Click += AbsoluteMove;
			btnGoHome.Click += (s, e) => Run(CurrentSession.GotoHomePosition(profileToken, null));
			btnSetHome.Click += SetHome;
			btnGoTo.Click += GoTo;
			btnDelete.Click += Delete;
			btnSetPreset.Click += SetPreset;
			valuePresetsList.SelectionChanged += (s, e) => btnGoTo.IsEnabled = btnDelete.IsEnabled = SelectedPreset != null;
		}

		/// <summary>Sends a command; an error stays in view until the next command.</summary>
		void Run<T>(FSharpAsync<T> command, Action<T> done = null) {
			ShowError(null);
			subscription.Add(command
				.ObserveOnCurrentDispatcher()
				.Subscribe(res => {
					if (done != null) {
						done(res);
					}
				}, err => {
					dbg.Error(err);
					ShowError(err.Message);
				}));
		}

		void ShowError(string text) {
			captionErrorMessage.Text = text ?? "";
			captionErrorMessage.Visibility = Show(!String.IsNullOrEmpty(text));
		}

		#region Presets

		PTZPreset SelectedPreset {
			get { return valuePresetsList.SelectedItem as PTZPreset; }
		}

		static string NameOf(PTZPreset preset) {
			return String.IsNullOrEmpty(preset.name) ? preset.token : preset.name;
		}

		void GoTo(object sender, RoutedEventArgs e) {
			if (SelectedPreset != null) {
				Run(CurrentSession.GotoPreset(profileToken, SelectedPreset.token, null));
			}
		}

		void Delete(object sender, RoutedEventArgs e) {
			var preset = SelectedPreset;
			if (preset != null && Confirm.Ask("Delete the preset \"" + NameOf(preset) + "\" from the camera? Tours and rules that use it may stop working.")) {
				Run(CurrentSession.RemovePreset(profileToken, preset.token), x => ReloadPresets());
			}
		}

		void SetHome(object sender, RoutedEventArgs e) {
			if (Confirm.Ask("Make where the camera points now its home position? This replaces the home position stored in the camera.")) {
				Run(CurrentSession.SetHomePosition(profileToken));
			}
		}

		void SetPreset(object sender, RoutedEventArgs e) {
			var name = valuePresetName.Text.Trim();
			if (name == "") {
				//the first number that is not taken
				name = Enumerable.Range(1, Presets.Count + 1).Select(i => "Preset " + i).First(n => Presets.All(p => p.name != n));
			} else if (Presets.Any(p => p.name == name)) {
				ShowError("There is already a preset with this name.");
				return;
			}
			Run(CurrentSession.SetPreset(profileToken, name, null), x => {
				valuePresetName.Text = "";
				ReloadPresets();
			});
		}

		void ReloadPresets() {
			Run(CurrentSession.GetPresets(profileToken), presets => {
				Presets.Clear();
				presets.ForEach(x => Presets.Add(x));
			});
		}

		#endregion Presets

		#region Absolute Move

		void ShowPosition(PTZStatus status) {
			var position = status.IfNotNull(s => s.position);
			if (position == null) {
				return;
			}
			Action<Slider, AbsMov, float> show = (slider, mov, pos) => {
				if (mov != null && !float.IsNaN(pos)) {
					slider.Value = mov.rng.Coerce(pos);
				}
			};
			if (position.panTilt != null) {
				show(sliderAbsPanValue, absMov.pan, position.panTilt.x);
				show(sliderAbsTiltValue, absMov.tilt, position.panTilt.y);
			}
			if (position.zoom != null) {
				show(sliderAbsZoomValue, absMov.zoom, position.zoom.x);
			}
		}

		void AbsoluteMove(object sender, RoutedEventArgs e) {
			var pan = absMov.pan;
			var tilt = absMov.tilt;
			var zoom = absMov.zoom;
			var position = new PTZVector() {
				// if one of pan or tilt isn't supported we will issue NAN as its value
				panTilt = pan == null && tilt == null ? null : new Vector2D() {
					x = pan != null ? pan.pos : float.NaN,
					y = tilt != null ? tilt.pos : float.NaN
				},
				zoom = zoom == null ? null : new Vector1D() { x = zoom.pos }
			};
			Run(CurrentSession.AbsoluteMove(profileToken, position, Speed(
				PanTiltSpeed(pan.IfNotNull(x => x.speed), tilt.IfNotNull(x => x.speed)),
				ZoomSpeed(zoom.IfNotNull(x => x.speed))
			)));
		}

		#endregion Absolute Move

		#region Speeds of absolute and relative moves: null means the camera's default

		static Vector2D PanTiltSpeed(AbsRelSpeed pan, AbsRelSpeed tilt) {
			if ((pan == null || pan.val == pan.def) && (tilt == null || tilt.val == tilt.def)) {
				return null;
			}
			return new Vector2D() { x = pan != null ? pan.val : float.NaN, y = tilt != null ? tilt.val : float.NaN };
		}

		static Vector1D ZoomSpeed(AbsRelSpeed zoom) {
			return zoom == null || zoom.val == zoom.def ? null : new Vector1D() { x = zoom.val };
		}

		static PTZSpeed Speed(Vector2D panTilt, Vector1D zoom) {
			return panTilt == null && zoom == null ? null : new PTZSpeed() { panTilt = panTilt, zoom = zoom };
		}

		#endregion

		#region Moves with the buttons

		//a null velocity is a stop
		LatestOnly<Vector2D> panTiltCommands;
		LatestOnly<Vector1D> zoomCommands;
		bool panTiltMoving, zoomMoving;

		//not in "subscription": a stop has to go out also after the page is closed
		void Send(FSharpAsync<Unit> command, bool isStop, Action ended) {
			command
				.ObserveOnCurrentDispatcher()
				.Subscribe(unit => ended(), err => {
					dbg.Error(err);
					ShowError(isStop ? "The camera didn't confirm that it stopped: " + err.Message : err.Message);
					ended();
				});
		}

		void HoldPanTilt(Vector2D velocity) {
			panTiltMoving = velocity != null;
			panTiltCommands.Set(velocity);
		}

		void HoldZoom(Vector1D velocity) {
			zoomMoving = velocity != null;
			zoomCommands.Set(velocity);
		}

		void BindPanTilt(HoldButton button, int panDir, int tiltDir) {
			button.Held += held => {
				if (held && moveMode == PTZMoveModes.Continuous) {
					ShowError(null);
					var pan = contMov.pan;
					var tilt = contMov.tilt;
					HoldPanTilt(new Vector2D() {
						x = pan != null ? (panDir == 0 ? pan.origin : pan.GetVal(panDir < 0)) : float.NaN,
						y = tilt != null ? (tiltDir == 0 ? tilt.origin : tilt.GetVal(tiltDir < 0)) : float.NaN
					});
				} else if (!held && panTiltMoving) {
					HoldPanTilt(null);
				}
			};
			button.Click += (s, e) => {
				if (moveMode == PTZMoveModes.Relative) {
					var pan = relMov.pan;
					var tilt = relMov.tilt;
					Run(CurrentSession.RelativeMove(profileToken, new PTZVector() {
						panTilt = new Vector2D() {
							x = pan != null ? (panDir == 0 ? pan.origin : pan.GetVal(panDir < 0)) : float.NaN,
							y = tilt != null ? (tiltDir == 0 ? tilt.origin : tilt.GetVal(tiltDir < 0)) : float.NaN
						}
					}, Speed(PanTiltSpeed(pan.IfNotNull(x => x.speed), tilt.IfNotNull(x => x.speed)), null)));
				}
			};
		}

		void BindZoom(HoldButton button, int dir) {
			button.Held += held => {
				if (held && moveMode == PTZMoveModes.Continuous) {
					ShowError(null);
					HoldZoom(new Vector1D() { x = contMov.zoom.GetVal(dir < 0) });
				} else if (!held && zoomMoving) {
					HoldZoom(null);
				}
			};
			button.Click += (s, e) => {
				if (moveMode == PTZMoveModes.Relative) {
					Run(CurrentSession.RelativeMove(profileToken, new PTZVector() {
						zoom = new Vector1D() { x = relMov.zoom.GetVal(dir < 0) }
					}, Speed(null, ZoomSpeed(relMov.zoom.speed))));
				}
			};
		}

		#endregion

		#region VideoPlayback

		IPlaybackSession playbackSession;
		void VideoStartup() {
			var playerAct = activityContext.container.Resolve<IVideoPlayerActivity>();

			var playerModel = new VideoPlayerActivityModel(
				streamSetup: new StreamSetup() {
					stream = StreamType.rtpUnicast,
					transport = new Transport() {
						protocol = AppDefaults.visualSettings.Transport_Type,
						tunnel = null
					}
				},
				profile: model.profile,
				showStreamUrl: false
			);

			disposables.Add(
				  activityContext.container.RunChildActivity(player, playerModel, (c, m) => playerAct.Run(c, m))
			);
		}

		public void Dispose() {
			Cancel();
		}

		public new bool Initialized(IPlaybackSession playbackSession) {
			this.playbackSession = playbackSession;
			return true;
		}

		public void Shutdown() {
		}
		#endregion VideoPlayback


		private void NotifyPropertyChanged(String info) {
			var prop_changed = this.PropertyChanged;
			if (prop_changed != null) {
				prop_changed(this, new PropertyChangedEventArgs(info));
			}
		}
		public event PropertyChangedEventHandler PropertyChanged;
	}

	public interface IPtzInfo {
		string ProfileToken { get; set; }
	}
	public class PtzInfo : IPtzInfo {
		public string ProfileToken { get; set; }
	}
}
