// The player as a plain C function, for odm.player.host (see NativePlayer.cs).
#include "odm.player.lib/core.h"
#include "odm.player.lib/Live555.hpp"

#include <Windows.h>

#include <exception>
#include <memory>

extern "C" {

	///<summary>Return false to end the playback. The session is for odm_player_close.</summary>
	typedef bool(__cdecl *InitializedCallback)(void* session);
	typedef void(__cdecl *ShutdownCallback)();
	typedef void(__cdecl *MetadataCallback)(void* buffer, int size, bool markerBit, int seqNum);

	// NativePlayer.Options has the same fields in the same order
	struct PlayerOptions {
		const char* url;
		const char* userName;			// UTF-8, null for no login
		const char* password;
		int transport;					// 0: UDP, 1: TCP, 2: HTTP
		int pixelFormat;				// 0: rgb24, 1: bgr24, 2: argb32, 3: bgra32
		int width;
		int height;
		int stride;
		unsigned char* scan0;			// null for no video
		unsigned char* signal;
		char* info;
		int infoSize;
		InitializedCallback initialized;
		ShutdownCallback shutdown;
		MetadataCallback metadata;		// null for no metadata
	};
}

namespace {

	class Controller : public onvifmp::IPlaybackController {
	public:
		explicit Controller(const PlayerOptions& options) : options(options) {}
		virtual bool Initialized(onvifmp::IPlaybackSession* session) { return options.initialized(session); }
		virtual void Shutdown() { options.shutdown(); }
	private:
		const PlayerOptions options;
	};

	AVPixelFormat PixelFormat(int format) {
		switch (format) {
			case 0: return AV_PIX_FMT_RGB24;
			case 1: return AV_PIX_FMT_BGR24;
			case 2: return AV_PIX_FMT_ARGB;
			case 3: return AV_PIX_FMT_BGRA;
			default: return AV_PIX_FMT_NONE;
		}
	}
}

///<summary>Plays a stream, and returns when that has ended.</summary>
///<returns>0, 1 for options that make no sense, 2 for a failure</returns>
extern "C" __declspec(dllexport) int __cdecl odm_player_play(const PlayerOptions* options) {
	if (options->transport < 0 || options->transport > 2 || (options->scan0 && PixelFormat(options->pixelFormat) == AV_PIX_FMT_NONE)) {
		return 1;
	}
	try {
		onvifmp::Live555 player;
		if (options->metadata) {
			player.SetMetadataOutput(options->metadata);
		}
		if (options->scan0) {
			auto buffer = std::make_shared<onvifmp::VideoBuffer>();
			buffer->pixelFormat = PixelFormat(options->pixelFormat);
			buffer->width = options->width;
			buffer->height = options->height;
			for (int i = 0; i < 4; ++i) {
				buffer->stride[i] = i ? 0 : options->stride;
				buffer->scan0[i] = i ? nullptr : options->scan0;
			}
			buffer->signal = options->signal;
			buffer->info = options->info;
			buffer->infoSize = options->infoSize;
			player.SetVideoOutput(buffer);
		}
		std::unique_ptr<Authenticator> login;
		if (options->userName) {
			login.reset(new Authenticator(options->userName, options->password));
		}
		onvifmp::MediaStreamInfo stream;
		stream.url = const_cast<char*>(options->url);
		stream.authenticator = login.get();
		stream.transport = static_cast<onvifmp::StreamTransport>(options->transport);
		Controller controller(*options);
		player.Run(&stream, &controller);
		return 0;
	} catch (const std::exception&) {
		return 2;
	}
}

///<summary>Ends a playback. From any thread, while odm_player_play runs.</summary>
extern "C" __declspec(dllexport) void __cdecl odm_player_close(void* session) {
	static_cast<onvifmp::IPlaybackSession*>(session)->Dispose();
}
