using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.core;
using odm.ui.viewModels;
using odm.ui.views;

namespace odm.tests
{
    /// <summary>Pinned devices, copied addresses and exported events.</summary>
    [TestClass]
    public class QuickFeaturesTests
    {
        string dir;

        [TestInitialize]
        public void Setup()
        {
            dir = Path.Combine(Path.GetTempPath(), "odm.tests_qf_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
        }

        [TestCleanup]
        public void Cleanup()
        {
            Directory.Delete(dir, true);
        }

        static Uri[] Uris(params string[] hosts)
        {
            return hosts.Select(h => new Uri("http://" + h + "/onvif/device_service")).ToArray();
        }

        [TestMethod]
        public void Pins_AreKept()
        {
            var path = Path.Combine(dir, "pinned.txt");
            var pins = new PinnedDevices(path);
            pins.Set(Uris("192.168.0.10", "169.254.1.1"), true);
            pins.Set(Uris("192.168.0.11:8080"), true);
            pins.Set(Uris("192.168.0.11:8080"), false);

            var later = new PinnedDevices(path);
            Assert.IsTrue(later.Contains(Uris("192.168.0.10")), "one of its addresses is enough");
            Assert.IsFalse(later.Contains(Uris("192.168.0.11:8080")));
            Assert.IsFalse(later.Contains(Uris("192.168.0.10:8080")), "another port is another device");
            Assert.IsFalse(later.Contains(null));
        }

        [TestMethod]
        public void PinnedDevices_ComeFirst()
        {
            var shown = new ObservableCollection<DeviceDescriptionHolder>();
            var devices = new DevicesObservableCollection();
            devices.AddBindedCollection(shown);
            Func<string, bool, DeviceDescriptionHolder> add = (name, manual) => {
                var device = new DeviceDescriptionHolder { Name = name, Location = "", IsManual = manual, Uris = Uris("192.168.0.1"), ManualDevice = new ManualDevice { DevUri = "http://192.168.0.1/" } };
                devices.Add(device);
                return device;
            };
            Func<string> order = () => string.Join(" ", shown.Select(d => d.Name));
            var manual1 = add("m1", true);
            add("f1", false);
            var found2 = add("f2", false);
            Assert.AreEqual("f1 f2 m1", order());

            manual1.IsPinned = true;
            devices.FilterDisplayList();
            Assert.AreEqual("m1 f1 f2", order());

            found2.IsPinned = true;
            devices.FilterDisplayList();
            Assert.AreEqual("f2 m1 f1", order());

            devices.Filter = "f";
            Assert.AreEqual("f2 f1", order());
            devices.Filter = "";
            Assert.AreEqual("f2 m1 f1", order(), "the order comes back after a search");

            found2.togglePin.Execute();
            Assert.IsFalse(found2.IsPinned);
        }

        [TestMethod]
        public void Addresses_AreCopiedWithoutLogin()
        {
            Assert.AreEqual("rtsp://192.168.0.10:554/a?b=1&c=x%20y", CameraAddress.ToCopy(" rtsp://192.168.0.10:554/a?b=1&c=x%20y "));
            Assert.AreEqual("rtsp://192.168.0.10/a@b", CameraAddress.ToCopy("rtsp://admin:se%40cret@192.168.0.10/a@b"));
            Assert.AreEqual("rtsp://192.168.0.10", CameraAddress.ToCopy("rtsp://admin:secret@192.168.0.10"));
            Assert.AreEqual("http://192.168.0.10/snap.jpg?x=1", CameraAddress.ToCopy("/snap.jpg?x=1", "http://192.168.0.10/onvif/media"));
            Assert.IsNull(CameraAddress.ToCopy(null));
            Assert.IsNull(CameraAddress.ToCopy(""));
            Assert.IsNull(CameraAddress.ToCopy("/snap.jpg"));
        }

        static MetadataEvent[] Events()
        {
            var xml = new XmlDocument();
            xml.LoadXml("<tt:Message xmlns:tt=\"http://www.onvif.org/ver10/schema\" UtcTime=\"2026-12-31T00:00:00Z\" PropertyOperation=\"Changed\">" +
                "<tt:Source><tt:SimpleItem Name=\"Rule\" Value=\"=1+1, &quot;gate&quot;\"/></tt:Source><tt:Data><tt:SimpleItem Name=\"IsInside\" Value=\"true\"/></tt:Data></tt:Message>");
            var topic = new global::onvif.services.TopicExpressionType { Any = new XmlNode[] { xml.CreateTextNode("tns1:RuleEngine/LineDetector/Crossed") } };
            return MetadataEventReader.Read(DeviceEvents.ToDocument(topic, xml.DocumentElement), new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc)).ToArray();
        }

        [TestMethod]
        public void Csv_HasOneSafeLinePerEvent()
        {
            var writer = new StringWriter();
            EventExport.WriteCsv(writer, Events());
            var lines = writer.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
            Assert.AreEqual(3, lines.Length);
            Assert.AreEqual("Received,Event,State,Rule,Source,Object,Values,Topic", lines[0]);
            //quoted, and not a formula
            StringAssert.Contains(lines[1], ",Line crossed,Started,\"'=1+1, \"\"gate\"\"\",");
            StringAssert.EndsWith(lines[1], ",tns1:RuleEngine/LineDetector/Crossed");
        }

        [TestMethod]
        public void Export_FollowsTheFileName()
        {
            var csv = Path.Combine(dir, "a.csv");
            var txt = Path.Combine(dir, "a.TXT");
            EventExport.Save(csv, Events());
            EventExport.Save(txt, Events());
            CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF }, File.ReadAllBytes(csv).Take(3).ToArray());
            StringAssert.StartsWith(File.ReadAllText(csv), "Received,");
            StringAssert.Contains(File.ReadAllText(txt), "PropertyOperation=\"Changed\"");
        }
    }
}
