#pragma once
#include "RTSPClient.hh"
#include "MediaSession.hh"
#include <climits>
#include <string>

namespace onvifmp{

	///<summary>An RTSP client whose requests wait for the reply. live555 only has asynchronous
	///requests; these run the event loop until the reply or the timeout, so streams that are
	///already set up keep receiving meanwhile. Not for use inside an event loop callback.
	///
	///Requests return 0 on success, the RTSP status of an error reply (e.g. 401), or a negative
	///value: the network error, or TimedOut.</summary>
	class RtspConnection : public RTSPClient{
	public:
		static const int TimedOut = INT_MIN;

		///<summary>Release with Medium::close. Connects on the first request.</summary>
		static RtspConnection* CreateNew(UsageEnvironment& env, const char* url, int verbosity, portNumBits httpPort){
			return new RtspConnection(env, url, verbosity, httpPort);
		}

		///<summary>The port in an RTSP URL, or 0 if live555 can't parse the URL.</summary>
		static portNumBits PortOf(UsageEnvironment& env, const char* url){
			auto parser = CreateNew(env, url, 0, 0);
			char* userName = nullptr;
			char* password = nullptr;
			NetAddress address;
			portNumBits port = 0;
			if(!parser->parseRTSPURL(url, userName, password, address, port)){
				port = 0;
			}
			delete[] userName;
			delete[] password;
			Medium::close(parser);
			return port;
		}

		int Options(Authenticator* authenticator, int timeoutSeconds, std::string& methods){
			Begin();
			return Wait(sendOptionsCommand(OnReply, authenticator), timeoutSeconds, &methods);
		}

		int Describe(Authenticator* authenticator, int timeoutSeconds, std::string& sdp){
			Begin();
			return Wait(sendDescribeCommand(OnReply, authenticator), timeoutSeconds, &sdp);
		}

		int Setup(MediaSubsession& subsession, bool overTcp, int timeoutSeconds){
			Begin();
			return Wait(sendSetupCommand(subsession, OnReply, False, overTcp), timeoutSeconds, nullptr);
		}

		int Play(MediaSession& session, int timeoutSeconds){
			Begin();
			return Wait(sendPlayCommand(session, OnReply), timeoutSeconds, nullptr);
		}

	protected:
		RtspConnection(UsageEnvironment& env, const char* url, int verbosity, portNumBits httpPort)
			: RTSPClient(env, url, verbosity, nullptr, httpPort, -1), finished(0), code(0){
		}

	private:
		EventLoopWatchVariable finished;
		int code;
		std::string text;

		void Begin(){
			finished = 0;
			code = 0;
			text.clear();
		}

		int Wait(unsigned cseq, int timeoutSeconds, std::string* reply){
			//(the reply handler may already have run: live555 calls it at once when it can't send)
			if(!finished){
				auto timer = envir().taskScheduler().scheduleDelayedTask(timeoutSeconds * 1000000LL, OnTimeout, this);
				envir().taskScheduler().doEventLoop(&finished);
				envir().taskScheduler().unscheduleDelayedTask(timer);
				if(code == TimedOut){
					changeResponseHandler(cseq, nullptr);	//(a late reply must not end a later wait)
				}
			}
			if(reply != nullptr){
				*reply = text;
			}
			return code;
		}

		static void OnReply(RTSPClient* client, int resultCode, char* resultString){
			auto self = static_cast<RtspConnection*>(client);
			self->code = resultCode;
			self->text = resultString != nullptr ? resultString : "";
			delete[] resultString;
			self->finished = 1;
		}

		static void OnTimeout(void* data){
			auto self = static_cast<RtspConnection*>(data);
			self->code = TimedOut;
			self->finished = 1;
		}
	};
}
