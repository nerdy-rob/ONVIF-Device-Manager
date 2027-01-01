using System;
using System.IO;
using System.Text;

namespace odm.player {

	public enum PlayerMessageKind : byte {
		//to the player process
		Play = 1,
		/// <summary>the answer to Opened: Flag is false if the picture is no longer wanted</summary>
		Accept,
		Close,
		//from the player process
		Opened,
		Metadata,
		/// <summary>the playback has ended, and is not to be started again</summary>
		Ended
	}

	public class PlayerMessage {
		public PlayerMessageKind kind;
		/// <summary>Accept: whether to go on. Metadata: the marker bit of the packet</summary>
		public bool flag;
		/// <summary>Metadata: the sequence number of the packet</summary>
		public int number;
		/// <summary>Metadata: the packet</summary>
		public byte[] data;
		/// <summary>Play</summary>
		public PlayerTask task;
	}

	/// <summary>What the player process is to do.</summary>
	public class PlayerTask {
		public VideoBuffer videoBuffer;
		public bool wantsMetadata;
		public MediaStreamInfo mediaStreamInfo;
	}

	/// <summary>
	/// The conversation between the app and a player process, over a pipe. Both ends are always of the same
	/// build. The picture itself goes through the shared memory of the VideoBuffer.
	/// </summary>
	public class PlayerLink {
		readonly BinaryReader reader;
		readonly BinaryWriter writer;
		readonly MemoryStream message = new MemoryStream();
		readonly Stream stream;

		public PlayerLink(Stream stream) {
			this.stream = stream;
			reader = new BinaryReader(stream, Encoding.UTF8);
			writer = new BinaryWriter(message, Encoding.UTF8);
		}

		/// <summary>Can be called from any thread. Throws an IOException when the other end is gone.</summary>
		public void Send(PlayerMessage m) {
			lock (message) {
				message.SetLength(0);
				writer.Write((byte)m.kind);
				switch (m.kind) {
					case PlayerMessageKind.Play:
						WriteTask(m.task);
						break;
					case PlayerMessageKind.Accept:
						writer.Write(m.flag);
						break;
					case PlayerMessageKind.Metadata:
						writer.Write(m.flag);
						writer.Write(m.number);
						writer.Write(m.data.Length);
						writer.Write(m.data);
						break;
				}
				writer.Flush();
				//in one piece
				stream.Write(message.GetBuffer(), 0, (int)message.Length);
				stream.Flush();
			}
		}

		public void Send(PlayerMessageKind kind, bool flag = false) {
			Send(new PlayerMessage { kind = kind, flag = flag });
		}

		/// <summary>The next message, or null when the other end is gone. For one thread.</summary>
		public PlayerMessage Read() {
			try {
				var m = new PlayerMessage { kind = (PlayerMessageKind)reader.ReadByte() };
				switch (m.kind) {
					case PlayerMessageKind.Play:
						m.task = ReadTask();
						break;
					case PlayerMessageKind.Accept:
						m.flag = reader.ReadBoolean();
						break;
					case PlayerMessageKind.Metadata:
						m.flag = reader.ReadBoolean();
						m.number = reader.ReadInt32();
						var size = reader.ReadInt32();
						m.data = reader.ReadBytes(size);
						if (m.data.Length != size) {
							return null;
						}
						break;
				}
				return m;
			} catch (IOException) {
				return null;
			} catch (ObjectDisposedException) {
				return null;
			}
		}

		void WriteTask(PlayerTask task) {
			var video = task.videoBuffer;
			writer.Write(video != null);
			if (video != null) {
				writer.Write(video.name);
				writer.Write(video.width);
				writer.Write(video.height);
				writer.Write(video.pixelFormat.id);
				writer.Write(video.stride);
			}
			writer.Write(task.wantsMetadata);
			var info = task.mediaStreamInfo;
			writer.Write(info.url);
			writer.Write((int)info.transport);
			writer.Write(info.userNameToken != null);
			if (info.userNameToken != null) {
				writer.Write(info.userNameToken.userName ?? "");
				writer.Write(info.userNameToken.password ?? "");
			}
		}

		PlayerTask ReadTask() {
			var task = new PlayerTask();
			if (reader.ReadBoolean()) {
				var name = reader.ReadString();
				var width = reader.ReadInt32();
				var height = reader.ReadInt32();
				var format = PixFrmt.GetById(reader.ReadInt32());
				task.videoBuffer = new VideoBuffer(name, width, height, format, reader.ReadInt32());
			}
			task.wantsMetadata = reader.ReadBoolean();
			var url = reader.ReadString();
			var transport = (MediaStreamInfo.Transport)reader.ReadInt32();
			UserNameToken token = null;
			if (reader.ReadBoolean()) {
				var userName = reader.ReadString();
				token = new UserNameToken(userName, reader.ReadString());
			}
			task.mediaStreamInfo = new MediaStreamInfo(url, transport, token);
			return task;
		}
	}
}
