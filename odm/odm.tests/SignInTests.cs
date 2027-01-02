using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.ServiceModel;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.FSharp.Control;
using Microsoft.FSharp.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.core;
using odm.onvif;
using odm.ui.core;

namespace odm.tests
{
    /// <summary>How a session signs in, against a small camera on this PC.</summary>
    [TestClass]
    public class SignInTests
    {
        const string User = "viewer", Password = "secret-1";

        /// <summary>Answers the time to anyone and its identity to whoever signs in.</summary>
        sealed class Camera : IDisposable
        {
            readonly HttpListener listener = new HttpListener();
            readonly bool digestOnly;
            public readonly Uri Address;
            public readonly List<string> Tokens = new List<string>();
            public int DigestAnswers;
            /// <summary>How many requests to turn down first because the camera is too busy.</summary>
            public int BusyFor;
            /// <summary>An HTTP status to send with the fault "Not now" instead of the identity.</summary>
            public int FaultStatus;

            public Camera(bool digestOnly)
            {
                this.digestOnly = digestOnly;
                var probe = new TcpListener(IPAddress.Loopback, 0);
                probe.Start();
                var port = ((IPEndPoint)probe.LocalEndpoint).Port;
                probe.Stop();
                Address = new Uri("http://localhost:" + port + "/onvif/device_service");
                listener.Prefixes.Add("http://localhost:" + port + "/");
                listener.Start();
                new Thread(Serve) { IsBackground = true }.Start();
            }

            void Serve()
            {
                try
                {
                    while (true) Answer(listener.GetContext());
                }
                catch (HttpListenerException) { }
                catch (ObjectDisposedException) { }
                catch (InvalidOperationException) { }
            }

            void Answer(HttpListenerContext context)
            {
                string request;
                using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8)) request = reader.ReadToEnd();
                if (BusyFor > 0)
                {
                    BusyFor--;
                    Send(context, 503, "");
                    return;
                }
                if (request.Contains("GetSystemDateAndTime"))
                {
                    Send(context, 200, "<d:GetSystemDateAndTimeResponse><d:SystemDateAndTime><t:DateTimeType>NTP</t:DateTimeType><t:DaylightSavings>false</t:DaylightSavings>"
                        + "<t:UTCDateTime><t:Time><t:Hour>1</t:Hour><t:Minute>2</t:Minute><t:Second>3</t:Second></t:Time><t:Date><t:Year>2026</t:Year><t:Month>5</t:Month><t:Day>6</t:Day></t:Date></t:UTCDateTime>"
                        + "</d:SystemDateAndTime></d:GetSystemDateAndTimeResponse>");
                    return;
                }
                lock (Tokens) Tokens.Add(request);
                if (digestOnly && !DigestAccepted(context.Request.Headers["Authorization"], context.Request.RawUrl))
                {
                    context.Response.AddHeader("WWW-Authenticate", "Digest realm=\"camera\", nonce=\"abc123\", qop=\"auth\"");
                    Send(context, 401, "");
                    return;
                }
                if (FaultStatus != 0)
                {
                    Send(context, FaultStatus, "<s:Fault><s:Code><s:Value>s:Sender</s:Value><s:Subcode><s:Value xmlns:e=\"http://www.onvif.org/ver10/error\">e:NotAuthorized</s:Value></s:Subcode></s:Code><s:Reason><s:Text xml:lang=\"en\">Not now</s:Text></s:Reason></s:Fault>");
                    return;
                }
                Send(context, 200, "<d:GetDeviceInformationResponse><d:Manufacturer>Simulated</d:Manufacturer><d:Model>m</d:Model><d:FirmwareVersion>1</d:FirmwareVersion><d:SerialNumber>2</d:SerialNumber><d:HardwareId>3</d:HardwareId></d:GetDeviceInformationResponse>");
            }

            bool DigestAccepted(string answer, string path)
            {
                if (answer == null || !answer.StartsWith("Digest ")) return false;
                Interlocked.Increment(ref DigestAnswers);
                Func<string, string> part = name => Regex.Match(answer, "[ ,]" + name + "=\"?([^\",]*)").Groups[1].Value;
                Func<string, string> md5 = text => { using (var h = MD5.Create()) return string.Concat(h.ComputeHash(Encoding.UTF8.GetBytes(text)).Select(b => b.ToString("x2"))); };
                var expected = md5(md5(User + ":camera:" + Password) + ":abc123:" + part("nc") + ":" + part("cnonce") + ":auth:" + md5("POST:" + path));
                return part("username") == User && part("response") == expected;
            }

            static void Send(HttpListenerContext context, int status, string body)
            {
                var bytes = Encoding.UTF8.GetBytes("<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:d=\"http://www.onvif.org/ver10/device/wsdl\" xmlns:t=\"http://www.onvif.org/ver10/schema\"><s:Body>" + body + "</s:Body></s:Envelope>");
                context.Response.StatusCode = status;
                context.Response.ContentType = "application/soap+xml; charset=utf-8";
                context.Response.ContentLength64 = bytes.Length;
                context.Response.OutputStream.Write(bytes, 0, bytes.Length);
                context.Response.Close();
            }

            public void Dispose() { listener.Close(); }
        }

        static string Manufacturer(Camera camera)
        {
            var factory = new NvtSessionFactory(new NetworkCredential(User, Password));
            var device = (IDeviceAsync)factory.CreateSession(camera.Address);
            return FSharpAsync.RunSynchronously(device.GetDeviceInformation(), FSharpOption<int>.Some(20000), FSharpOption<CancellationToken>.None).Manufacturer;
        }

        [TestMethod]
        public void TokenHasTheUsualForm_AndTheCamerasTime()
        {
            using (var camera = new Camera(false))
            {
                Assert.AreEqual("Simulated", Manufacturer(camera));
                Func<string, string> field = name => Regex.Match(camera.Tokens.First(), "<(?:\\w+:)?" + name + "\\b[^>]*>([^<]*)<").Groups[1].Value;
                var nonce = Convert.FromBase64String(field("Nonce"));
                var created = field("Created");
                Assert.AreEqual(16, nonce.Length);
                StringAssert.Matches(created, new Regex("^2026-05-06T01:02:\\d\\dZ$"));
                using (var sha = SHA1.Create())
                {
                    var digest = Convert.ToBase64String(sha.ComputeHash(nonce.Concat(Encoding.UTF8.GetBytes(created + Password)).ToArray()));
                    Assert.AreEqual(digest, field("Password"));
                }
                Assert.AreEqual(0, camera.DigestAnswers);
            }
        }

        [TestMethod]
        public void ABusyCameraIsAskedAgain_AndTheTokenStillHasItsTime()
        {
            using (var camera = new Camera(false) { BusyFor = 3 })
            {
                Assert.AreEqual("Simulated", Manufacturer(camera));
                Assert.AreEqual(0, camera.BusyFor);
                StringAssert.Contains(camera.Tokens.First(), ">2026-05-06T01:02:");
                Assert.IsTrue(CameraCall.IsBusy(camera.Address));
            }
        }

        [TestMethod]
        public void TheCamerasOwnReasonIsSeen_WhateverTheHttpStatus()
        {
            foreach (var status in new[] { 400, 401, 500 })
            {
                using (var camera = new Camera(false) { FaultStatus = status })
                {
                    Exception error = null;
                    try { Manufacturer(camera); } catch (Exception err) { error = err; }
                    Assert.IsInstanceOfType(error, typeof(FaultException), status + ": " + error);
                    Assert.AreEqual("Not now", DeviceStates.Detail(error));
                    Assert.AreEqual(DeviceState.LoginRefused, DeviceStates.ForError(error));
                }
            }
        }

        [TestMethod]
        public void HttpDigestIsAnswered_WhenTheCameraAsksForIt()
        {
            using (var camera = new Camera(true))
            {
                Assert.AreEqual("Simulated", Manufacturer(camera));
                Assert.AreNotEqual(0, camera.DigestAnswers);
            }
        }
    }
}
