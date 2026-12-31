using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.views;

namespace odm.tests
{
    [TestClass]
    public class MetadataEventsTests
    {
        static readonly DateTime now = new DateTime(2026, 12, 31, 0, 0, 0, DateTimeKind.Utc);

        static string Items(string list, string items)
        {
            //"Rule=door,ObjectId=5"
            return items == "" ? "" : "<tt:" + list + ">" + string.Concat(items.Split(',').Select(i => i.Split('=')).Select(i =>
                "<tt:SimpleItem Name=\"" + i[0] + "\" Value=\"" + i[1] + "\"/>")) + "</tt:" + list + ">";
        }

        static string Event(string topic, string source, string data, string operation = "Changed", string key = "")
        {
            return "<tt:Event><n:NotificationMessage><n:Topic>" + topic + "</n:Topic><n:Message><tt:Message UtcTime=\"2026-12-31T00:00:00Z\" PropertyOperation=\"" + operation + "\">" +
                Items("Source", source) + Items("Key", key) + Items("Data", data) + "</tt:Message></n:Message></n:NotificationMessage></tt:Event>";
        }

        static string Document(string content)
        {
            return "<tt:MetadataStream xmlns:tt=\"http://www.onvif.org/ver10/schema\" xmlns:n=\"http://docs.oasis-open.org/wsn/b-2\">" + content + "</tt:MetadataStream>";
        }

        static MetadataEvent Read(string content)
        {
            var xml = new XmlDocument();
            xml.LoadXml(Document(content));
            return MetadataEventReader.Read(xml, now).Single();
        }

        const string scene = "<tt:VideoAnalytics><tt:Frame UtcTime=\"2026-12-31T00:00:00Z\"><tt:Object ObjectId=\"1\"><tt:Appearance><tt:Class><tt:Type>Human</tt:Type></tt:Class></tt:Appearance></tt:Object></tt:Frame></tt:VideoAnalytics>";

        static XmlDocument Notification(string topic, string data, string operation = "Changed")
        {
            var xml = new XmlDocument();
            xml.LoadXml("<tt:Message xmlns:tt=\"http://www.onvif.org/ver10/schema\" UtcTime=\"2026-12-31T00:00:00Z\" PropertyOperation=\"" + operation + "\">" + Items("Data", data) + "</tt:Message>");
            return DeviceEvents.ToDocument(new global::onvif.services.TopicExpressionType { Any = new XmlNode[] { xml.CreateTextNode(topic) } }, xml.DocumentElement);
        }

        [TestMethod]
        public void DeviceEvents_AreReadLikeMetadata()
        {
            var events = new DeviceEvents();
            events.Add(Notification("tns1:RuleEngine/LineDetector/Crossed", "ObjectId=5"), now);
            events.Add(DeviceEvents.ToDocument(null, null), now);
            var read = events.Read().Take(1);
            Assert.AreEqual(2, read.Count);
            Assert.AreEqual("Line crossed", read[0].Name);
            Assert.AreEqual("5", read[0].ObjectId);
            StringAssert.Contains(read[0].Xml, "UtcTime");
            Assert.AreEqual("Event without a topic", read[1].Name);
        }

        [TestMethod]
        public void DeviceEvents_KeepTheirPlace()
        {
            var events = new DeviceEvents();
            var reader = events.Read();
            events.Add(Notification("a/First", "x=1"), now);
            Assert.AreEqual(1, reader.Take(50).Count);
            Assert.AreEqual(0, reader.Take(50).Count);
            for (var i = 0; i < DeviceEvents.Max + 5; ++i) events.Add(Notification("a/More", "x=1"), now);
            Assert.AreEqual(DeviceEvents.Max, reader.Take(50).Count);
            //a page that is opened later starts with what is still there
            Assert.AreEqual(DeviceEvents.Max, events.Read().Take(50).Count);
            reader.Clear();
            Assert.AreEqual(0, events.Read().Take(50).Count);
            events.Add(Notification("a/Last", "x=1"), now);
            Assert.AreEqual(1, reader.Take(50).Count);
            Assert.AreEqual((DeviceEvents.Max + 7) + " events", reader.CountsText);
        }

        [TestMethod]
        public void DeviceEvents_ForgetWhatIsActive_WhenTheSubscriptionEnds()
        {
            var events = new DeviceEvents();
            var reader = events.Read();
            events.Add(Notification("tns1:VideoSource/MotionAlarm", "State=true", "Initialized"), now);
            Assert.AreEqual(1, reader.Active.Items.Length);
            var version = reader.Active.Version;
            events.Fail("refused");
            Assert.AreEqual(0, reader.Active.Items.Length);
            Assert.AreNotEqual(version, reader.Active.Version);
            Assert.IsTrue(reader.HasFailed);
            Assert.AreEqual("The event subscription has stopped", reader.GetHealth(DateTime.UtcNow).Headline);
            events.Restart();
            Assert.IsFalse(reader.HasFailed);
        }

        [TestMethod]
        public void EventHealth_SaysWhatToExpect()
        {
            Assert.AreEqual(MetadataHealthState.Waiting, MetadataHealth.OfEvents(now, null, now.AddSeconds(3), null).State);
            Assert.AreEqual("No events for 1 min", MetadataHealth.OfEvents(now, null, now.AddSeconds(65), null).Headline);
            Assert.AreEqual("Last event 2 min ago", MetadataHealth.OfEvents(now, now, now.AddSeconds(125), null).Headline);
            Assert.AreEqual("Could not subscribe to events", MetadataHealth.OfEvents(now, null, now, "refused").Headline);
        }

        [TestMethod]
        public void Topics_AreNamedInWords()
        {
            Assert.AreEqual("Motion", MetadataEventReader.NameOf("tns1:VideoSource/MotionAlarm"));
            Assert.AreEqual("Object inside field", MetadataEventReader.NameOf("tns1:RuleEngine/FieldDetector/ObjectsInside"));
            Assert.AreEqual("Line crossed", MetadataEventReader.NameOf("tns1:RuleEngine/tns1:LineDetector/tns1:Crossed"));
            Assert.AreEqual("Count aggregation counter", MetadataEventReader.NameOf("tns1:RuleEngine/CountAggregation/Counter"));
            Assert.AreEqual("Detected sound", MetadataEventReader.NameOf("tns1:Audio/DetectedSound"));
            Assert.AreEqual("SD card full", MetadataEventReader.NameOf("x:Storage/SDCardFull"));
            Assert.AreEqual("Event without a topic", MetadataEventReader.NameOf(""));
            Assert.AreEqual("/", MetadataEventReader.NameOf("/"));
        }

        [TestMethod]
        public void Event_IsReadWithRuleStateAndObject()
        {
            var e = Read(Event("tns1:RuleEngine/FieldDetector/ObjectsInside", "VideoSource=v1,Rule=Lawn", "IsInside=true,ObjectId=5"));
            Assert.IsTrue(e.IsEvent);
            Assert.AreEqual(true, e.State);
            Assert.AreEqual("Started", e.StateText);
            Assert.AreEqual("Lawn", e.Where);
            Assert.AreEqual("5", e.ObjectId);
            Assert.AreEqual("IsInside=true, ObjectId=5", e.Values);
            StringAssert.Contains(e.Xml, "ObjectsInside");
        }

        [TestMethod]
        public void StateText_TellsTheFirstReportFromAChange()
        {
            Assert.AreEqual("Already on", Read(Event("a/B", "", "State=1", "Initialized")).StateText);
            Assert.AreEqual("Off", Read(Event("a/B", "", "State=0", "Initialized")).StateText);
            Assert.AreEqual("Ended", Read(Event("a/B", "", "State=false")).StateText);
            Assert.AreEqual("Removed", Read(Event("a/B", "", "", "Deleted")).StateText);
            Assert.AreEqual("", Read(Event("a/B", "", "Count=1")).StateText);
            Assert.IsNull(Read(Event("a/B", "", "State=Idle")).State);
        }

        [TestMethod]
        public void SceneDescription_IsNotAnEvent()
        {
            var e = Read(scene);
            Assert.IsFalse(e.IsEvent);
            Assert.AreEqual("Objects=1, Human=1", e.Summary);
        }

        [TestMethod]
        public void TextFromTheCamera_StaysOnOneShortLine()
        {
            var e = Read(Event("a/B", "Rule=x&#10;y", "Text=" + new string('z', 5000)));
            Assert.AreEqual("x y", e.Rule);
            Assert.IsTrue(e.Values.Length <= 301);
        }

        [TestMethod]
        public void ActiveEvents_StartAndEndPerSourceAndObject()
        {
            const string topic = "tns1:RuleEngine/FieldDetector/ObjectsInside";
            var active = new ActiveEvents();
            Assert.IsTrue(active.Update(Read(Event(topic, "Rule=A", "IsInside=true,ObjectId=1"))));
            Assert.IsFalse(active.Update(Read(Event(topic, "Rule=A", "IsInside=true,ObjectId=1"))));
            active.Update(Read(Event(topic, "Rule=A", "IsInside=true,ObjectId=2")));
            active.Update(Read(Event(topic, "Rule=B", "IsInside=true,ObjectId=1")));
            Assert.AreEqual(3, active.Items.Length);
            Assert.IsTrue(active.Update(Read(Event(topic, "Rule=A", "IsInside=false,ObjectId=1"))));
            Assert.AreEqual(2, active.Items.Length);
            Assert.IsTrue(active.Update(Read(Event(topic, "Rule=A", "IsInside=false"))));
            StringAssert.StartsWith(active.Items.Single().Detail, "B, object 1, since ");
            Assert.IsTrue(active.Update(Read(Event(topic, "Rule=B", "", "Deleted"))));
            Assert.AreEqual(0, active.Items.Length);
        }

        [TestMethod]
        public void ActiveEvents_IgnoreEventsWithoutStateAndAreLimited()
        {
            var active = new ActiveEvents();
            Assert.IsFalse(active.Update(Read(Event("tns1:RuleEngine/LineDetector/Crossed", "Rule=A", "ObjectId=1"))));
            Assert.IsFalse(active.Update(Read(scene)));
            for (var i = 0; i < ActiveEvents.Max + 5; ++i)
                active.Update(Read(Event("a/B", "Rule=r" + i, "State=true")));
            Assert.AreEqual(ActiveEvents.Max, active.Items.Length);
        }

        [TestMethod]
        public void Health_SaysWhetherTheStreamWorks()
        {
            Assert.AreEqual(MetadataHealthState.Waiting, MetadataHealth.Of(now, null, now.AddSeconds(3), null).State);
            Assert.AreEqual("No metadata has arrived for 1 min", MetadataHealth.Of(now, null, now.AddSeconds(65), null).Headline);
            Assert.AreEqual(MetadataHealthState.Receiving, MetadataHealth.Of(now, now, now.AddSeconds(3), null).State);
            Assert.AreEqual("Quiet for 1 h 1 min", MetadataHealth.Of(now, now, now.AddSeconds(3660), null).Headline);
            Assert.AreEqual("refused", MetadataHealth.Of(now, null, now, "refused").Hint);
        }

        [TestMethod]
        public void Page_ShowsEventsNewestFirst_AndHoldsThemWhilePaused()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    CheckPage();
                }
                catch (Exception err)
                {
                    error = err;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.IsNull(error, "" + error);
        }

        static void CheckPage()
        {
            using (var feed = new MetadataFeed(null))
            {
                Action<string> receive = content => feed.Receive(new MemoryStream(Encoding.UTF8.GetBytes(Document(content))));
                var page = new MetadataPage();
                var list = (ListBox)page.FindName("eventList");
                var pause = (Button)page.FindName("pauseButton");
                Action click = () => pause.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                receive(Event("tns1:VideoSource/MotionAlarm", "Source=1", "State=true"));
                receive(Event("tns1:RuleEngine/LineDetector/Crossed", "Rule=Gate", "ObjectId=1"));
                receive(scene);
                page.Show(feed).Dispose();
                Assert.AreEqual("Line crossed,Motion", string.Join(",", list.Items.Cast<MetadataEvent>().Select(e => e.Name)));
                Assert.AreEqual("Active now (1)", ((TextBlock)page.FindName("activeHeader")).Text);
                Assert.AreEqual("3 documents, none lost", ((TextBlock)page.FindName("counts")).Text);
                Assert.AreEqual(3, ((ListView)page.FindName("topicsList")).Items.Count);

                click();
                receive(Event("tns1:VideoSource/MotionAlarm", "Source=1", "State=false"));
                page.Show(feed).Dispose();
                Assert.AreEqual(2, list.Items.Count);
                Assert.AreEqual("Resume (1 new)", pause.Content);
                Assert.AreEqual("Active now", ((TextBlock)page.FindName("activeHeader")).Text);
                click();
                Assert.AreEqual("Ended", ((MetadataEvent)list.Items[0]).StateText);

                list.SelectedIndex = 0;
                StringAssert.Contains(((TextBox)page.FindName("detailsText")).Text, "MotionAlarm");

                page.ShowError("refused");
                Assert.AreEqual("refused", ((TextBlock)page.FindName("healthHint")).Text);
            }
        }
    }
}
