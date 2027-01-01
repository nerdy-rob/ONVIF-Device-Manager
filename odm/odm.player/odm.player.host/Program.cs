using System;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Threading;
using odm.player;
using utils;

namespace odm.hosting {

	/// <summary>The player process: plays what it is told over the pipe that the app gives it (see HostedPlayer).</summary>
	static class Program {

		[STAThread]
		static void Main(string[] args) {
			AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException;
			try {
				var name = CommandLineArgs.Parse(args).GetParamAsString("pipe");
				using (var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous)) {
					pipe.Connect(10000);
					var link = new PlayerLink(pipe);
					var first = link.Read();
					if (first != null && first.kind == PlayerMessageKind.Play) {
						new Playback(link).Run(first.task);
					}
				}
			} catch (Exception err) {
				log.WriteError(err);
			}
			log.WriteInfo("host process terminated....");
		}

		static void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e) {
			log.WriteError("Unhandled exception was caught: " + e.ExceptionObject);
			Process.GetCurrentProcess().Kill();
		}

		class Playback : IPlaybackController, IMetadataReceiver {
			readonly PlayerLink link;
			readonly ManualResetEvent answered = new ManualResetEvent(false);
			volatile bool accepted;
			volatile IPlaybackSession session;

			public Playback(PlayerLink link) {
				this.link = link;
			}

			public void Run(PlayerTask task) {
				new Thread(Listen) { IsBackground = true, Name = "app link" }.Start();
				var live555 = new Live555(task.videoBuffer, task.wantsMetadata ? this : null);
				live555.Play(task.mediaStreamInfo, this);
			}

			void Listen() {
				for (; ; ) {
					var m = link.Read();
					if (m == null) {
						//the app is gone
						Process.GetCurrentProcess().Kill();
						return;
					}
					switch (m.kind) {
						case PlayerMessageKind.Accept:
							accepted = m.flag;
							answered.Set();
							break;
						case PlayerMessageKind.Close:
							var opened = session;
							if (opened == null) {
								Process.GetCurrentProcess().Kill();
								return;
							}
							//also if the app hasn't answered yet
							answered.Set();
							opened.Close();
							break;
					}
				}
			}

			bool IPlaybackController.Initialized(IPlaybackSession playbackSession) {
				session = playbackSession;
				link.Send(PlayerMessageKind.Opened);
				answered.WaitOne();
				return accepted;
			}

			void IPlaybackController.Shutdown() {
				link.Send(PlayerMessageKind.Ended);
			}

			void IMetadataReceiver.ProcessMetadata(IntPtr buffer, int size, bool markerBit, int seqNum) {
				var packet = new byte[size];
				Marshal.Copy(buffer, packet, 0, size);
				link.Send(new PlayerMessage { kind = PlayerMessageKind.Metadata, flag = markerBit, number = seqNum, data = packet });
			}
		}
	}
}
