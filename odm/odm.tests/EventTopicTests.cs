using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.views;

namespace odm.tests
{
    /// <summary>
    /// Which alarms the live video shows for the event topics of different cameras. The messages follow the
    /// ONVIF specifications; they were not recorded from cameras.
    /// </summary>
    [TestClass]
    public class EventTopicTests
    {
        const string Concrete = "http://docs.oasis-open.org/wsn/t-1/TopicExpression/Concrete";
        const string ConcreteSet = "http://www.onvif.org/ver10/tev/topicExpression/ConcreteSet";

        readonly List<VAAlarm> shown = new List<VAAlarm>();
        MetadataProcessor processor;

        [TestInitialize]
        public void Setup()
        {
            var events = new EventMetadataProcessor();
            events.Processors.Add(new MotionAlarmMetadataProcessor(null, null, Show, Show, null));
            events.Processors.Add(new RegionMotionAlarmMetadataProcessor(null, null, Show, Show, null));
            events.Processors.Add(new LoiteringAlarmMetadataProcessor(null, null, Show, Show, null));
            events.Processors.Add(new AbandonedItemAlarmMetadataProcessor(null, null, Show, Show, null));
            events.Processors.Add(new TripwireAlarmMetadataProcessor(null, null, Show, Show, null));
            events.Processors.Add(new TamperingDetectorAlarmMetadataProcessor(null, null, Show, Show, null));
            events.Processors.Add(new RuleAlarmMetadataProcessor(null, null, Show, Show, null));
            processor = new MetadataProcessor(events, null);
        }

        void Show(VAEntitySnapshot snapshot)
        {
            var alarm = (VAAlarm)snapshot.Create();
            alarm.Update(snapshot, x => x, y => y);
            shown.Add(alarm);
        }

        static string Items(string element, string items)
        {
            return items == null ? "" : "<tt:" + element + ">" + string.Concat(items.Split(';').Select(item =>
                "<tt:SimpleItem Name=\"" + item.Split('=')[0] + "\" Value=\"" + item.Split('=')[1] + "\"/>")) + "</tt:" + element + ">";
        }

        VAAlarm Send(string topic, string data, string source = "Rule=r1", string key = null, string dialect = Concrete, string operation = " PropertyOperation=\"Changed\"")
        {
            shown.Clear();
            var xml = "<tt:MetadataStream xmlns:tt=\"http://www.onvif.org/ver10/schema\" xmlns:wsnt=\"http://docs.oasis-open.org/wsn/b-2\">" +
                "<tt:Event><wsnt:NotificationMessage><wsnt:Topic Dialect=\"" + dialect + "\">" + topic + "</wsnt:Topic><wsnt:Message>" +
                "<tt:Message UtcTime=\"2026-12-31T00:00:00Z\"" + operation + ">" +
                Items("Source", source) + Items("Key", key) + Items("Data", data) +
                "</tt:Message></wsnt:Message></wsnt:NotificationMessage></tt:Event></tt:MetadataStream>";
            processor.Process(new MemoryStream(Encoding.UTF8.GetBytes(xml)));
            Assert.AreEqual(0, processor.Monitor.Unreadable);
            return shown.SingleOrDefault();
        }

        [TestMethod]
        public void TopicsThatOdmAlwaysKnew_StillWork()
        {
            Assert.IsInstanceOfType(Send("tns1:VideoAnalytics/tnsx:MotionAlarm", "State=true"), typeof(MotionAlarm));
            Assert.AreEqual("RegionMotionAlarm: r1, 7", Send("tns1:RuleEngine/FieldDetector/ObjectIsInside", "State=true", key: "ObjectId=7").ToString());
            Assert.AreEqual("LoiteringAlarm: r1, 7", Send("tns1:RuleEngine/FieldDetector/tnsx:LoiteringAlarm", "State=true", key: "ObjectId=7").ToString());
            Assert.AreEqual("AbandonedItemAlarm: r1, 7", Send("tns1:RuleEngine/FieldDetector/tnsx:AbandonedAlarm", "State=true", key: "ObjectId=7").ToString());
            Assert.AreEqual("TripwireAlarm: r1, 7", Send("tns1:RuleEngine/LineDetector/tnsx:Object", "HasCrossed=true", key: "ObjectId=7").ToString());
            Assert.AreEqual("SignalLoss", Send("tns1:VideoSource/tnsx:SignalLoss", "State=true").ToString());
        }

        [TestMethod]
        public void StandardMotionTopics_AreMotionAlarms()
        {
            Assert.IsTrue(Send("tns1:VideoSource/MotionAlarm", "State=true", "Source=v1").State);
            Assert.IsTrue(Send("tns1:RuleEngine/CellMotionDetector/Motion", "IsMotion=true").State);
            Assert.IsFalse(Send("tns1:RuleEngine/CellMotionDetector/Motion", "IsMotion=false").State);
            Assert.IsTrue(Send("tns1:RuleEngine/MotionRegionDetector/Motion", "State=1", "RuleName=r1").State);
            Assert.IsInstanceOfType(shown.Single(), typeof(MotionAlarm));
        }

        [TestMethod]
        public void StandardRuleTopics_AreRecognized()
        {
            var inside = Send("tns1:RuleEngine/FieldDetector/ObjectsInside", "ObjectId=7;IsInside=true");
            Assert.AreEqual("RegionMotionAlarm: r1, 7", inside.ToString());
            Assert.IsTrue(inside.State);
            Assert.IsFalse(Send("tns1:RuleEngine/FieldDetector/ObjectsInside", "IsInside=false").State);
            Assert.IsInstanceOfType(Send("tns1:RuleEngine/LoiteringDetector/ObjectIsLoitering", "ObjectId=7"), typeof(LoiteringAlarm));
            Assert.IsTrue(shown.Single().State);
            Assert.IsInstanceOfType(Send("tns1:RuleEngine/ObjectAbandoned", "ObjectId=7"), typeof(AbandonedItemAlarm));
        }

        [TestMethod]
        public void LineCrossing_WithoutOperationOrState_IsShown()
        {
            var alarm = Send("tns1:RuleEngine/LineDetector/Crossed", "ObjectId=7", operation: "");
            Assert.AreEqual("TripwireAlarm: r1, 7", alarm.ToString());
            Assert.IsTrue(alarm.State);
        }

        [TestMethod]
        public void StandardTamperingTopics_AreRecognized()
        {
            Assert.AreEqual("ImageTooDark", Send("tns1:VideoSource/ImageTooDark/ImagingService", "State=true").ToString());
            Assert.AreEqual("GlobalSceneChange", Send("tns1:VideoSource/GlobalSceneChange/AnalyticsService", "State=true").ToString());
        }

        [TestMethod]
        public void PrefixesAndDialect_DoNotMatter()
        {
            Assert.IsInstanceOfType(Send("ns0:VideoAnalytics/vendor:MotionAlarm", "State=true", dialect: ConcreteSet), typeof(MotionAlarm));
        }

        [TestMethod]
        public void UnknownAnalyticsTopics_WithAState_AreShownByName()
        {
            var alarm = Send("tnsaxis:CameraApplicationPlatform/ObjectAnalytics/Device1Scenario1", "active=1", null);
            Assert.AreEqual("Device1Scenario1", alarm.ToString());
            Assert.IsTrue(alarm.State);
            Assert.AreEqual("SmokeDetected: r1", Send("tns1:RuleEngine/x:MyDetector/x:SmokeDetected", "State=true").ToString());
        }

        [TestMethod]
        public void OtherEvents_AreNotShown()
        {
            Assert.IsNull(Send("tns1:Device/Trigger/DigitalInput", "LogicalState=true"));
            Assert.IsNull(Send("tns1:RuleEngine/CountAggregation/Counter", "Count=12"));
        }
    }
}
