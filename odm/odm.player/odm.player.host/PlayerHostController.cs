using System;

namespace odm.player {

	public interface IPlayer: IDisposable {
		void SetVideoBuffer(VideoBuffer videoBuffer);
		void SetMetadataReciever(IMetadataReceiver metadataReceiver);
		IDisposable Play(MediaStreamInfo mediaStreamInfo, IPlaybackController playbackController);
	}
}
