using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Xml;
using System.Xml.Schema;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.core;
using odm.ui.views;
using Config = onvif.services.Config;
using ConfigDescription = onvif.services.ConfigDescription;
using ItemList = onvif.services.ItemList;
using ItemListDescription = onvif.services.ItemListDescription;

namespace odm.tests
{
    /// <summary>Questions, unexpected errors, the clock, the event search, saved events and exported rules.</summary>
    [TestClass]
    public class SafetyAndTuningTests
    {
        static readonly DateTime noon = new DateTime(2027, 1, 2, 12, 0, 0, DateTimeKind.Utc);

        [TestMethod]
        public void Question_NamesTheDevices()
        {
            Assert.AreEqual("1 device?\n\nGate", Confirm.List(new[] { " Gate " }));
            Assert.AreEqual("2 devices?\n\nGate\n(no name)", Confirm.List(new[] { "Gate", null }));
            var many = Confirm.List(Enumerable.Range(1, 13).Select(i => "cam" + i));
            StringAssert.StartsWith(many, "13 devices?\n\ncam1\n");
            StringAssert.EndsWith(many, "\ncam10\nand 3 more");
        }

        [TestMethod]
        public void UnexpectedError_SaysWhatWentWrong()
        {
            var cause = new IOException("The disk is full.");
            Assert.AreEqual("The disk is full.", UnexpectedError.Describe(new TargetInvocationException(new AggregateException(cause))));
            Assert.AreEqual("outer", UnexpectedError.Describe(new InvalidOperationException("outer", cause)));
            StringAssert.Contains(UnexpectedError.Question(cause), "The disk is full.");
        }

        [TestMethod]
        public void Clock_IsComparedInWords()
        {
            const string rest = " this PC's clock. The times in its events and recordings differ by as much.";
            StringAssert.StartsWith(ClockDifference.Describe(noon.AddSeconds(-2), noon), "The same as");
            StringAssert.StartsWith(ClockDifference.Describe(noon.AddSeconds(1), noon), "The same as");
            Assert.AreEqual("1 minute 5 seconds ahead of" + rest, ClockDifference.Describe(noon.AddSeconds(64.5), noon));
            Assert.AreEqual("11 hours behind" + rest, ClockDifference.Describe(noon.AddHours(-11).AddSeconds(-0.5), noon));
            Assert.AreEqual("1 day 2 hours ahead of" + rest, ClockDifference.Describe(noon.AddHours(26).AddMinutes(3), noon));
        }

        static XmlDocument Notification()
        {
            var xml = new XmlDocument();
            xml.LoadXml("<tt:Message xmlns:tt=\"http://www.onvif.org/ver10/schema\" UtcTime=\"2027-01-02T12:00:00Z\" PropertyOperation=\"Changed\">" +
                "<tt:Source><tt:SimpleItem Name=\"Rule\" Value=\"Front gate\"/></tt:Source><tt:Data><tt:SimpleItem Name=\"ObjectId\" Value=\"42\"/></tt:Data></tt:Message>");
            var topic = new global::onvif.services.TopicExpressionType { Any = new XmlNode[] { xml.CreateTextNode("tns1:RuleEngine/LineDetector/Crossed") } };
            return DeviceEvents.ToDocument(topic, xml.DocumentElement);
        }

        [TestMethod]
        public void Search_FindsEveryWord()
        {
            var e = MetadataEventReader.Read(Notification(), noon).Single();
            foreach (var search in new[] { null, "", "  ", "line", "GATE crossed", "42", "linedetector front" })
            {
                Assert.IsTrue(EventSearch.Matches(e, search), search);
            }
            Assert.IsFalse(EventSearch.Matches(e, "gate motion"), "every word must be there");
        }

        [TestMethod]
        public void DeviceEvents_AreSaved()
        {
            var dir = Path.Combine(Path.GetTempPath(), "odm.tests_st_" + Guid.NewGuid().ToString("N"));
            try
            {
                var events = new DeviceEvents { Capture = new MetadataCapture(dir, "events-fe80::1") };
                var reader = events.Read();
                Assert.IsFalse(Directory.Exists(dir), "no file before there is an event");
                events.Add(Notification(), noon);
                var file = Directory.GetFiles(dir).Single();
                StringAssert.StartsWith(Path.GetFileName(file), "events-fe80__1-");
                Assert.AreEqual("1 event\nSaving to " + file, reader.CountsText);
                events.Dispose();
                events.Add(Notification(), noon);
                var line = JsonDocument.Parse(File.ReadAllLines(file).Single()).RootElement;
                Assert.AreEqual("2027-01-02T12:00:00.000Z", line.GetProperty("time").GetString());
                StringAssert.Contains(line.GetProperty("xml").GetString(), "Front gate");
            }
            finally
            {
                if (Directory.Exists(dir))
                {
                    Directory.Delete(dir, true);
                }
            }
        }

        [TestMethod]
        public void Rules_AreExportedWithTheirTypes()
        {
            const string tt = "http://www.onvif.org/ver10/schema", xs = XmlSchema.Namespace;
            var schemas = new XmlSchemaSet();
            schemas.Add(XmlSchema.Read(new StringReader("<xs:schema xmlns:xs=\"" + xs + "\" targetNamespace=\"urn:cam\">" +
                "<xs:simpleType name=\"Direction\"><xs:restriction base=\"xs:string\"><xs:enumeration value=\"Left\"/><xs:enumeration value=\"Any\"/></xs:restriction></xs:simpleType>" +
                "<xs:simpleType name=\"Level\"><xs:restriction base=\"xs:int\"><xs:minInclusive value=\"1\"/><xs:maxInclusive value=\"10\"/></xs:restriction></xs:simpleType></xs:schema>"), null));
            schemas.Compile();
            var line = new XmlDocument();
            line.LoadXml("<tt:Polyline xmlns:tt=\"" + tt + "\"><tt:Point x=\"-0.5\" y=\"0\"/></tt:Polyline>");
            Func<string, string, string, ItemListDescription.SimpleItemDescription> setting = (name, type, ns) =>
                new ItemListDescription.SimpleItemDescription { name = name, type = new XmlQualifiedName(type, ns) };

            var bytes = RuleExport.Write(new RuleExport.Content {
                Device = "192.168.0.10", Time = new DateTimeOffset(2027, 1, 2, 20, 0, 0, TimeSpan.FromHours(11)),
                Rules = new[] { new Config {
                    name = "Front \"gate\"", type = new XmlQualifiedName("LineDetector", tt),
                    parameters = new ItemList {
                        simpleItem = new[] { new ItemList.SimpleItem { name = "Direction", value = "Any" }, new ItemList.SimpleItem { name = "FtpPassword", value = "hunter2" } },
                        elementItem = new[] { new ItemList.ElementItem { name = "Segments", any = line.DocumentElement } }
                    } } },
                RuleTypes = new[] { new ConfigDescription {
                    name = new XmlQualifiedName("LineDetector", tt),
                    parameters = new ItemListDescription { simpleItemDescription = new[] { setting("Direction", "Direction", "urn:cam"), setting("Level", "Level", "urn:cam"), setting("Armed", "boolean", xs) } },
                    messages = new[] { new ConfigDescription.Messages { parentTopic = "tns1:RuleEngine/LineDetector/Crossed", data = new ItemListDescription { simpleItemDescription = new[] { setting("ObjectId", "ObjectRefType", tt) } } } }
                } },
                RuleSchemas = schemas
            });

            var root = JsonDocument.Parse(bytes).RootElement;
            Assert.AreEqual("2027-01-02T20:00:00+11:00", root.GetProperty("exported").GetString());
            var rule = root.GetProperty("rules")[0];
            Assert.AreEqual("Front \"gate\"", rule.GetProperty("name").GetString());
            Assert.AreEqual("Any", rule.GetProperty("settings")[0].GetProperty("value").GetString());
            StringAssert.Contains(rule.GetProperty("shapes")[0].GetProperty("xml").GetString(), "x=\"-0.5\"");
            Assert.IsFalse(System.Text.Encoding.UTF8.GetString(bytes).Contains("hunter2"), "no passwords");

            var type = root.GetProperty("supportedRules")[0];
            var settings = type.GetProperty("settings");
            CollectionAssert.AreEqual(new[] { "Left", "Any" }, settings[0].GetProperty("allowed").EnumerateArray().Select(v => v.GetString()).ToArray());
            Assert.AreEqual("urn:cam", settings[0].GetProperty("namespace").GetString());
            Assert.AreEqual("1", settings[1].GetProperty("minInclusive").GetString());
            Assert.AreEqual("10", settings[1].GetProperty("maxInclusive").GetString());
            Assert.AreEqual("int", settings[1].GetProperty("basedOn").GetString());
            Assert.AreEqual("boolean", settings[2].GetProperty("type").GetString());
            Assert.AreEqual("tns1:RuleEngine/LineDetector/Crossed", type.GetProperty("events")[0].GetProperty("topic").GetString());
            Assert.AreEqual(0, root.GetProperty("modules").GetArrayLength());
        }

        //what a camera sends without saying what its own types are
        static System.Collections.Generic.List<string> EditorTexts(Config config, ConfigDescription description)
        {
            var texts = new System.Collections.Generic.List<string>();
            Exception error = null;
            var thread = new System.Threading.Thread(() => {
                try
                {
                    var parser = new odm.ui.controls.XmlParserFactory(config, description, null);
                    Action<object> walk = null;
                    walk = o => {
                        if (o is System.Windows.Controls.TextBlock) { texts.Add(((System.Windows.Controls.TextBlock)o).Text); }
                        if (o is System.Windows.Controls.TextBox) { texts.Add("[" + ((System.Windows.Controls.TextBox)o).Text + "]"); }
                        if (o is System.Windows.Controls.Panel) { foreach (var child in ((System.Windows.Controls.Panel)o).Children) { walk(child); } }
                        if (o is System.Windows.Controls.ContentControl) { walk(((System.Windows.Controls.ContentControl)o).Content); }
                    };
                    walk(parser.GetSimpleItemsControl());
                    walk(parser.GetElementItemsControl());
                }
                catch (Exception err) { error = err; }
            });
            thread.SetApartmentState(System.Threading.ApartmentState.STA);
            thread.Start();
            thread.Join();
            Assert.IsNull(error, error == null ? "" : error.ToString());
            return texts;
        }

        [TestMethod]
        public void Modify_OpensWithoutADescriptionOfTheTypes()
        {
            const string tt = "http://www.onvif.org/ver10/schema";
            var type = new XmlQualifiedName("LineDetector", tt);
            var xml = new XmlDocument();
            xml.LoadXml("<tt:Polyline xmlns:tt=\"" + tt + "\"><tt:Point x=\"-0.5\" y=\"0\"/><tt:Label>gate</tt:Label></tt:Polyline>");
            var config = new Config {
                name = "Front gate", type = type,
                parameters = new ItemList {
                    simpleItem = new[] { new ItemList.SimpleItem { name = "Direction", value = "Any" } },
                    elementItem = new[] { new ItemList.ElementItem { name = "Segments", any = xml.DocumentElement }, new ItemList.ElementItem { name = "Empty" } }
                } };
            var before = xml.OuterXml;
            var texts = EditorTexts(config, new ConfigDescription { name = type, parameters = new ItemListDescription {
                simpleItemDescription = new[] { new ItemListDescription.SimpleItemDescription { name = "Direction", type = new XmlQualifiedName("Direction", "urn:cam") } } } });
            CollectionAssert.Contains(texts, "[Any]");
            CollectionAssert.Contains(texts, "[-0.5]", "a point can be moved");
            CollectionAssert.Contains(texts, "[gate]");
            Assert.AreEqual(before, xml.OuterXml, "opening it changes nothing");

            EditorTexts(new Config { name = "a", type = type }, new ConfigDescription { name = type });
        }

        [TestMethod]
        public void RuleTypes_AreFilledIn()
        {
            const string tt = "http://www.onvif.org/ver10/schema";
            var types = new[] { new ConfigDescription { name = new XmlQualifiedName("LineDetector", tt) } };
            Assert.AreSame(types[0], RuleTypes.Describe(new Config { type = new XmlQualifiedName("LineDetector", tt) }, types));
            Assert.AreSame(types[0], RuleTypes.Describe(new Config { type = new XmlQualifiedName("LineDetector", "urn:cam") }, types));
            var unknown = RuleTypes.Describe(new Config { type = new XmlQualifiedName("Own", "urn:cam"), parameters = new ItemList { simpleItem = new[] { new ItemList.SimpleItem { name = "Level", value = "3" } } } }, types);
            Assert.AreEqual("Level", unknown.parameters.simpleItemDescription.Single().name);
            Assert.AreEqual("Own", RuleTypes.Describe(new Config { type = new XmlQualifiedName("Own", "urn:cam") }, null).name.Name);

            Assert.AreEqual(4, RuleTypes.DefaultShape(new XmlQualifiedName("PolygonConfiguration", tt)).GetElementsByTagName("Point", tt).Count);
            Assert.AreEqual(2, RuleTypes.DefaultShape(new XmlQualifiedName("PolylineArray", tt)).GetElementsByTagName("Point", tt).Count);
            Assert.IsNull(RuleTypes.DefaultShape(new XmlQualifiedName("CellLayout", tt)));
            Assert.IsNull(RuleTypes.DefaultShape(null));
        }

        [TestMethod]
        public void Export_OfADeviceWithoutAnalytics()
        {
            var root = JsonDocument.Parse(RuleExport.Write(new RuleExport.Content())).RootElement;
            Assert.AreEqual(0, root.GetProperty("supportedModules").GetArrayLength());
        }
    }
}
