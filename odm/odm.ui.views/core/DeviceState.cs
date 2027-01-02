using System;
using System.Net;
using System.Net.Http;
using System.ServiceModel;
using System.ServiceModel.Security;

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
                if (IsLoginRefusal(err))
                    return DeviceState.LoginRefused;
            }
            for (var err = error; err != null; err = err.InnerException)
            {
                if (err is TimeoutException || err is EndpointNotFoundException)
                    return DeviceState.Unreachable;
            }
            return DeviceState.Failed;
        }

        /// <summary>The error's own words, on one line and not too long.</summary>
        public static string Detail(Exception error)
        {
            while (error is AggregateException && error.InnerException != null)
                error = error.InnerException;
            var text = string.Join(" ", (error.Message ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries));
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
            var http = err as HttpRequestException;
            if (http != null && (http.StatusCode == HttpStatusCode.Unauthorized || http.StatusCode == HttpStatusCode.Forbidden))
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
