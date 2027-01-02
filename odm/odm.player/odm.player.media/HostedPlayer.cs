using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Reactive.Disposables;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using utils;

namespace odm.player {

	/// <summary>
	/// Plays a stream in a process of its own, so that a fault in a decoder doesn't take the app down. The
	/// process is started again if it ends unexpectedly. It ends by itself when the app is gone.
	/// </summary>
	public class HostedPlayer : IPlayer {
		readonly object syn = new object();
		readonly PlayerTask task = new PlayerTask();
		IMetadataReceiver metadataReceiver;
		IPlaybackController playbackController;
		PlayerLink link;
		Process process;
		Timer timer;
		volatile bool closed, shutdown;

		class Session : IPlaybackSession {
			readonly PlayerLink link;
			public Session(PlayerLink link) {
				this.link = link;
			}
			public void Close() {
				SendClose(link);
			}
		}

		static void SendClose(PlayerLink link) {
			try {
				link.Send(PlayerMessageKind.Close);
			} catch (Exception) {
				//it is gone already
			}
		}

		public void SetVideoBuffer(VideoBuffer videoBuffer) {
			task.videoBuffer = videoBuffer;
		}

		public void SetMetadataReciever(IMetadataReceiver metadataReceiver) {
			this.metadataReceiver = metadataReceiver;
			task.wantsMetadata = metadataReceiver != null;
		}

		public IDisposable Play(MediaStreamInfo mediaStreamInfo, IPlaybackController playbackController) {
			//fix url
			var url = new Uri(mediaStreamInfo.url);
			if (url == null || !url.IsAbsoluteUri) {
				throw new Exception("Invalid playback url");
			}
			if (mediaStreamInfo.transport != MediaStreamInfo.Transport.Http) {
				if (String.Compare(url.Scheme, "rtsp", true) != 0) {
					throw new Exception("Invalid playback url");
				}
			} else if (String.Compare(url.Scheme, "rtsp", true) != 0) {
				int defPort;
				if (String.Compare(url.Scheme, Uri.UriSchemeHttp, true) == 0) {
					defPort = 80;
				} else if (String.Compare(url.Scheme, Uri.UriSchemeHttps, true) == 0) {
					defPort = 443;
				} else {
					throw new Exception("Invalid playback url");
				}
				var ub = new UriBuilder(url);
				ub.Scheme = "rtsp";
				if (ub.Port == -1) {
					ub.Port = defPort;
				}
				url = ub.Uri;
				mediaStreamInfo = new MediaStreamInfo(url.ToString(), mediaStreamInfo.transport, mediaStreamInfo.userNameToken);
			}

			task.mediaStreamInfo = mediaStreamInfo;
			this.playbackController = playbackController;
			Start();
			return Disposable.Create(Dispose);
		}

		void Start() {
			lock (syn) {
				if (closed) {
					return;
				}
				var name = "OnvifLens-player-" + Guid.NewGuid();
				//the login goes through this pipe, so only for the same user
				var security = new PipeSecurity();
				security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User, PipeAccessRights.FullControl, AccessControlType.Allow));
				var pipe = NamedPipeServerStreamAcl.Create(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0x10000, 0x10000, security);
				try {
					var args = new CommandLineArgs();
					args.Add("pipe", new List<string> { name });
					var pi = new ProcessStartInfo() {
						FileName = Path.Combine(AppContext.BaseDirectory, "odm.player.host.exe"),
						UseShellExecute = false,
						Arguments = String.Join(" ", args.Format()),
					};
					pi.EnvironmentVariables["PATH"] = String.Join("; ", Bootstrapper.specialFolders.dlls.Select(sfd => sfd.directory.FullName).AppendItem(pi.EnvironmentVariables["PATH"]));
					process = Process.Start(pi);
				} catch (Exception) {
					pipe.Dispose();
					throw;
				}
				var started = process;
				new Thread(() => Serve(pipe, started)) { IsBackground = true, Name = "player link" }.Start();
			}
		}

		//runs until the player process is gone
		void Serve(NamedPipeServerStream pipe, Process process) {
			var ended = false;
			using (pipe) {
				try {
					var link = Connect(pipe, process);
					if (link != null) {
						ended = Listen(link);
					}
				} catch (Exception err) {
					dbg.Error(err);
				}
			}
			lock (syn) {
				link = null;
				if (this.process == process) {
					this.process = null;
				}
				if (!closed && !ended) {
					timer = new Timer(state => Restart(), null, 1500, Timeout.Infinite);
				}
			}
			process.Dispose();
		}

		void Restart() {
			lock (syn) {
				if (timer != null) {
					timer.Dispose();
					timer = null;
				}
			}
			try {
				Start();
			} catch (Exception err) {
				dbg.Error(err);
			}
		}

		PlayerLink Connect(NamedPipeServerStream pipe, Process process) {
			var connecting = pipe.BeginWaitForConnection(null, null);
			while (!connecting.AsyncWaitHandle.WaitOne(250)) {
				if (process.HasExited) {
					return null;
				}
			}
			pipe.EndWaitForConnection(connecting);
			var connected = new PlayerLink(pipe);
			lock (syn) {
				if (closed) {
					//not told what to play, it ends
					return null;
				}
				connected.Send(new PlayerMessage { kind = PlayerMessageKind.Play, task = task });
				link = connected;
			}
			return connected;
		}

		/// <summary>Returns whether the playback ended in good order.</summary>
		bool Listen(PlayerLink link) {
			for (var ended = false; ; ) {
				var m = link.Read();
				if (m == null) {
					return ended;
				}
				if (closed) {
					continue;
				}
				switch (m.kind) {
					case PlayerMessageKind.Opened:
						link.Send(PlayerMessageKind.Accept, playbackController.Initialized(new Session(link)));
						break;
					case PlayerMessageKind.Metadata:
						ProcessMetadata(m);
						break;
					case PlayerMessageKind.Ended:
						ended = shutdown = true;
						playbackController.Shutdown();
						break;
				}
			}
		}

		void ProcessMetadata(PlayerMessage m) {
			var handle = GCHandle.Alloc(m.data, GCHandleType.Pinned);
			try {
				metadataReceiver.ProcessMetadata(handle.AddrOfPinnedObject(), m.data.Length, m.flag, m.number);
			} catch (Exception err) {
				log.WriteError(err);
			} finally {
				handle.Free();
			}
		}

		public void Dispose() {
			PlayerLink link;
			int id;
			lock (syn) {
				if (closed) {
					return;
				}
				closed = true;
				link = this.link;
				id = process != null ? process.Id : 0;
				if (timer != null) {
					timer.Dispose();
					timer = null;
				}
			}
			if (playbackController != null && !shutdown) {
				playbackController.Shutdown();
			}
			if (id == 0) {
				return;
			}
			ThreadPool.QueueUserWorkItem(state => {
				//the player says goodbye to the camera and ends; if it can't, it is ended
				if (link != null) {
					SendClose(link);
				}
				try {
					using (var p = Process.GetProcessById(id)) {
						if (!p.WaitForExit(3000)) {
							p.Kill();
						}
					}
				} catch (Exception) {
					//it is gone already
				}
			});
		}
	}
}
