using System;
using System.Net;
using System.Runtime.CompilerServices;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Security;
using System.Xml;

namespace odm.ui.core
{
    /// <summary>What the device list knows about a device since the last refresh.</summary>
    public enum DeviceState
    {
        Checking,
        Online,
        LoginRefused,
        /// <summary>The device answered, but not with its identity.</summary>
        Failed,
        Unreachable
    }

    public static class DeviceStates
    {
        /// <summary>Why a device that answered the first contact didn't return its identity.</summary>
        public static DeviceState ForError(Exception error)
        {
            for (var err = error; err != null; err = err.InnerException)
            {
                if (IsLoginRefusal(err) || IsLoginRefusal(CorrectError(err)))
                    return DeviceState.LoginRefused;
            }
            for (var err = error; err != null; err = err.InnerException)
            {
                if (err is TimeoutException || err is EndpointNotFoundException)
                    return DeviceState.Unreachable;
            }
            return DeviceState.Failed;
        }

        /// <summary>
        /// Some devices send a SOAP fault with an HTTP error status, which WCF reports as a
        /// ProtocolException. This returns the fault that the device sent.
        /// </summary>
        public static Exception CorrectError(Exception error) {
            //the response can be read only once
            return error == null ? null : corrected.GetValue(error, ReadFault);
        }
        static readonly ConditionalWeakTable<Exception, Exception> corrected = new ConditionalWeakTable<Exception, Exception>();

        static Exception ReadFault(Exception error) {
            //a busy device can say more in its answer too
            if (!(error is ProtocolException || error is ServerTooBusyException)) {
                return error;
            }
            var webException = error.InnerException as WebException;
            if (webException == null) {
                return error;
            }
            var response = webException.Response as HttpWebResponse;
            if (response == null) {
                return error;
            }
            try {
                using (var stream = response.GetResponseStream()) {
                    using (var xmlReader = XmlReader.Create(stream)) {
                        var msg = Message.CreateMessage(xmlReader, int.MaxValue, MessageVersion.Soap12WSAddressing10);
                        if (msg.IsFault) {
                            var fault = MessageFault.CreateFault(msg, Int16.MaxValue);
                            return new FaultException(fault);
                        }
                    }
                }
            } catch {
                return error;
            }

            return error;
        }

        /// <summary>The error's own words, on one line and not too long.</summary>
        public static string Detail(Exception error)
        {
            while (error is AggregateException && error.InnerException != null)
                error = error.InnerException;
            var text = string.Join(" ", (CorrectError(error).Message ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
            return text.Length > 200 ? text.Substring(0, 200) + "\u2026" : text;
        }

        static bool IsLoginRefusal(Exception err)
        {
            var fault = err as FaultException;
            if (fault != null)
            {
                for (var code = fault.Code; code != null; code = code.SubCode)
                {
                    if (code.Name == "NotAuthorized" || code.Name == "FailedAuthentication")
                        return true;
                }
            }
            if (err is MessageSecurityException)
                return true;
            var web = err as WebException;
            var response = web == null ? null : web.Response as HttpWebResponse;
            if (response != null && (response.StatusCode == HttpStatusCode.Unauthorized || response.StatusCode == HttpStatusCode.Forbidden))
                return true;
            //some devices send the reason only as text
            var text = err.Message ?? "";
            return text.IndexOf("not authorized", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("unauthorized", StringComparison.OrdinalIgnoreCase) >= 0
                || text.IndexOf("token could not be authenticated", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>The state to show after trying another login: a refusal explains more than a later failure.</summary>
        public static DeviceState Combine(DeviceState earlier, DeviceState latest)
        {
            return earlier == DeviceState.LoginRefused ? earlier : latest;
        }

        public static string Describe(DeviceState state, bool ownLogin, bool anonymous)
        {
            switch (state)
            {
                case DeviceState.Online:
                    return ownLogin ? "Online, own login" : anonymous ? "Online, no login" : "Online, shared login";
                case DeviceState.LoginRefused:
                    return ownLogin ? "Own login refused" : "Login refused";
                case DeviceState.Failed:
                    return "Answered with an error";
                case DeviceState.Unreachable:
                    return "Can\u2019t be reached";
                default:
                    return "Checking\u2026";
            }
        }
    }
}
