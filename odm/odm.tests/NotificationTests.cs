using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using IPAddress = System.Net.IPAddress;
using System.Text;
using System.Threading;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.core;
using onvif.services;
using onvif.utils;
using utils;

namespace odm.tests
{
    /// <summary>What devices send by themselves: events (base notification) and Hello and Bye.</summary>
    [TestClass]
    public class NotificationTests
    {
        const string Notify = "<s:Envelope xmlns:s=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:n=\"http://docs.oasis-open.org/wsn/b-2\" xmlns:tns1=\"http://www.onvif.org/ver10/topics\"><s:Header/><s:Body><n:Notify><n:NotificationMessage>"
            + "<n:Topic Dialect=\"http://www.onvif.org/ver10/tev/topicExpression/ConcreteSet\">tns1:VideoSource/MotionAlarm</n:Topic>"
            + "<n:Message><t:Message xmlns:t=\"http://www.onvif.org/ver10/schema\" UtcTime=\"2026-05-06T01:02:03Z\"/></n:Message></n:NotificationMessage></n:Notify></s:Body></s:Envelope>";

        static Stream Text(string text) { return new MemoryStream(Encoding.UTF8.GetBytes(text)); }

        [TestMethod]
        public void ASentEventIsReceived()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var address = new Uri("http://127.0.0.1:" + ((IPEndPoint)probe.LocalEndpoint).Port + "/subscription-7");
            probe.Stop();
            var events = new List<NotificationMessageHolderType>();
            using (var arrived = new ManualResetEvent(false))
            using (var consumer = new NotificationConsumer(address, Microsoft.FSharp.Core.FuncConvert.FromAction<NotificationMessageHolderType[]>(m => { events.AddRange(m); arrived.Set(); })))
            using (var device = new HttpClient())
            {
                consumer.Open();
                //without the slash at the end, as the address was given to the device
                var answer = device.PostAsync(address, new StringContent(Notify, Encoding.UTF8, "application/soap+xml")).Result;
                Assert.AreEqual(HttpStatusCode.Accepted, answer.StatusCode);
                Assert.IsTrue(arrived.WaitOne(5000));
            }
            Assert.AreEqual(1, events.Count);
            Assert.AreEqual("Message", events[0].Message.LocalName);
        }

        [TestMethod]
        public void WhatIsNoEventIsLeftAside()
        {
            Assert.AreEqual(0, NotificationConsumer.Parse(Text("not xml")).Length);
            Assert.AreEqual(0, NotificationConsumer.Parse(Text("<a/>")).Length);
            Assert.AreEqual(0, NotificationConsumer.Parse(Text("<!DOCTYPE a [<!ENTITY x 'y'>]>" + Notify)).Length);
        }

        [TestMethod]
        public void NamespacesAreFoundInTheReaderOfWcfToo()
        {
            //topics are written with prefixes, so without these no event would be recognised
            var reader = XmlDictionaryReader.CreateTextReader(Encoding.UTF8.GetBytes("<a xmlns:tns1=\"u:1\"><b xmlns:x=\"u:2\">tns1:c</b></a>"), XmlDictionaryReaderQuotas.Max);
            reader.ReadToFollowing("b");
            var found = reader.GetNamespacesInScope();
            Assert.AreEqual("u:1", found["tns1"]);
            Assert.AreEqual("u:2", found["x"]);
        }

        static string Announcement(string kind, string addresses)
        {
            return "<e:Envelope xmlns:e=\"http://www.w3.org/2003/05/soap-envelope\" xmlns:w=\"http://schemas.xmlsoap.org/ws/2004/08/addressing\" xmlns:d=\"http://schemas.xmlsoap.org/ws/2005/04/discovery\">"
                + "<e:Header><d:AppSequence InstanceId=\"5\" MessageNumber=\"9\"/></e:Header><e:Body><d:" + kind + "><w:EndpointReference><w:Address>urn:uuid:1</w:Address></w:EndpointReference>"
                + addresses + "</d:" + kind + "></e:Body></e:Envelope>";
        }

        [TestMethod]
        public void HelloAndByeAreRead()
        {
            var hello = UnicastProbe.ParseAnnouncement(Announcement("Hello", "<d:XAddrs>http://192.168.1.5/onvif/device_service</d:XAddrs>"), "Hello");
            Assert.AreEqual("http://192.168.1.5/onvif/device_service", hello.metadata.ListenUris[0].OriginalString);
            var bye = UnicastProbe.ParseAnnouncement(Announcement("Bye", ""), "Bye");
            Assert.AreEqual("urn:uuid:1", bye.metadata.Address.Uri.OriginalString);
            Assert.AreEqual(5L, bye.sequence.InstanceId);
            Assert.IsNull(UnicastProbe.ParseAnnouncement(Announcement("Hello", ""), "Hello"), "of no use without an address");
            Assert.IsNull(UnicastProbe.ParseAnnouncement(Announcement("Hello", "<d:XAddrs>http://1.2.3.4/</d:XAddrs>"), "Bye"));
        }

        [TestMethod]
        public void MessagesOfADeviceAreOrdered()
        {
            var first = new DiscoveryMessageSequence(5, null, 9);
            Assert.IsTrue(new DiscoveryMessageSequence(5, null, 10).CompareTo(first) > 0);
            Assert.IsTrue(new DiscoveryMessageSequence(6, null, 1).CompareTo(first) > 0, "the device has started again");
            Assert.IsFalse(new DiscoveryMessageSequence(5, new Uri("urn:a"), 10).CanCompareTo(first));
            Assert.IsFalse(first.CanCompareTo(null));
        }
    }
}
