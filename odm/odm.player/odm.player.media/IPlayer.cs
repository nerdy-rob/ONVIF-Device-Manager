using System;

namespace odm.player {

	public interface IPlaybackSession {
		void Close();
	}

	public interface IPlaybackController {
		/// <summary>Returns false if the picture is no longer wanted.</summary>
		bool Initialized(IPlaybackSession playbackSession);
		void Shutdown();
	}

	public interface IPlayer: IDisposable {
		void SetVideoBuffer(VideoBuffer videoBuffer);
		void SetMetadataReciever(IMetadataReceiver metadataReceiver);
		IDisposable Play(MediaStreamInfo mediaStreamInfo, IPlaybackController playbackController);
	}
}
