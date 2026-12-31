using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Controls;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.player;
using odm.ui.views;

namespace odm.tests
{
    /// <summary>
    /// The metadata pages' stream handling: counts, topic list, saving to disk, and not waiting for the screen.
    /// </summary>
    [TestClass]
    public class MetadataFeedTests
    {
        string directory;

        [TestInitialize]
        public void Setup()
        {
            directory = Path.Combine(Path.GetTempPath(), "odm-tests-" + Guid.NewGuid().ToString("N"));
        }

        [TestCleanup]
        public void Cleanup()
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }

        static void Receive(MetadataFeed feed, string text)
        {
            feed.Receive(new MemoryStream(Encoding.UTF8.GetBytes(text)));
        }

        static string Event(string topic, string source, string data, string operation = "Changed")
        {
            return "<tt:MetadataStream xmlns:tt=\"http://www.onvif.org/ver10/schema\" xmlns:wsnt=\"http://docs.oasis-open.org/wsn/b-2\">" +
                "<tt:Event><wsnt:NotificationMessage><wsnt:Topic>" + topic + "</wsnt:Topic><wsnt:Message>" +
                "<tt:Message UtcTime=\"2026-12-31T00:00:00Z\" PropertyOperation=\"" + operation + "\">" +
                "<tt:Source><tt:SimpleItem Name=\"Rule\" Value=\"" + source + "\"/></tt:Source>" +
                "<tt:Data><tt:SimpleItem Name=\"State\" Value=\"" + data + "\"/></tt:Data>" +
                "</tt:Message></wsnt:Message></wsnt:NotificationMessage></tt:Event></tt:MetadataStream>";
        }

        [TestMethod]
        public void ReadableAndUnreadableDocuments_AreCounted()
        {
            using (var feed = new MetadataFeed(null))
            {
                Receive(feed, Event("tns1:A/B", "r", "true"));
                Receive(feed, "<cut");
                Assert.AreEqual(2, feed.Monitor.Received);
                Assert.AreEqual(1, feed.Monitor.Unreadable);
                Assert.AreEqual(1, feed.TakePending(10).Count);
            }
        }

        [TestMethod]
        public void PacketLoss_IsCountedThroughTheReceiver()
        {
            using (var feed = new MetadataFeed(null))
            {
                var receiver = feed.CreateReceiver();
                var buffer = Marshal.StringToHGlobalAnsi("<a/>");
                try
                {
                    receiver.ProcessMetadata(buffer, 4, true, 1);
                    receiver.ProcessMetadata(buffer, 4, true, 2);
                    receiver.ProcessMetadata(buffer, 4, true, 4);
                    receiver.ProcessMetadata(buffer, 4, true, 5);
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
                Assert.AreEqual(2, feed.Monitor.Received);
                Assert.AreEqual(1, feed.Monitor.PacketLoss);
                StringAssert.Contains(feed.StatusText, "2 received, 1 lost in transit");
            }
        }

        [TestMethod]
        public void Topics_AreCountedPerSource_WithTheLastValues()
        {
            using (var feed = new MetadataFeed(null))
            {
                Receive(feed, Event("tns1:A/B", "door", "true"));
                Receive(feed, Event("tns1:A/B", "gate", "true"));
                Receive(feed, Event("tns1:A/B", "door", "false"));
                var topics = feed.Monitor.GetTopics();
                Assert.AreEqual(2, topics.Length);
                Assert.AreEqual("tns1:A/B", topics[0].Topic);
                Assert.AreEqual("Rule=door", topics[0].Source);
                Assert.AreEqual(2, topics[0].Count);
                Assert.AreEqual("State=false", topics[0].LastValues);
                Assert.AreEqual("Changed", topics[0].Operation);
                Assert.AreEqual(1, topics[1].Count);
            }
        }

        [TestMethod]
        public void SceneDescription_IsSummarizedByObjectType()
        {
            using (var feed = new MetadataFeed(null))
            {
                Receive(feed, "<m><VideoAnalytics><Frame>" +
                    "<Object ObjectId=\"1\"><Appearance><Class><Type Likelihood=\"0.9\">Human</Type></Class></Appearance></Object>" +
                    "<Object ObjectId=\"2\"><Appearance><Class><ClassCandidate><Type>Human</Type></ClassCandidate></Class></Appearance></Object>" +
                    "<Object ObjectId=\"3\"/>" +
                    "</Frame></VideoAnalytics></m>");
                var topic = feed.Monitor.GetTopics().Single();
                Assert.AreEqual("(scene description)", topic.Topic);
                Assert.AreEqual("Objects=3, Human=2", topic.LastValues);
            }
        }

        [TestMethod]
        public void TopicList_IsLimited()
        {
            using (var feed = new MetadataFeed(null))
            {
                for (var i = 0; i < MetadataMonitor.MaxTopics + 10; ++i)
                    Receive(feed, Event("tns1:A/B", "rule" + i, "true"));
                Assert.AreEqual(MetadataMonitor.MaxTopics, feed.Monitor.GetTopics().Length);
            }
        }

        [TestMethod]
        public void ScreenThatNeverReads_LosesTheOldestDocumentsOnly()
        {
            using (var feed = new MetadataFeed(null))
            {
                for (var i = 0; i < MetadataFeed.MaxPending + 5; ++i)
                    Receive(feed, "<a><n>" + i + "</n></a>");
                var pending = feed.TakePending(int.MaxValue);
                Assert.AreEqual(MetadataFeed.MaxPending, pending.Count);
                Assert.AreEqual("5", pending[0].InnerText);
                StringAssert.Contains(feed.StatusText, "5 not shown");
            }
        }

        [TestMethod]
        public void EntityDeclarations_AreNotExpanded()
        {
            using (var feed = new MetadataFeed(null))
            {
                Receive(feed, "<!DOCTYPE a [<!ENTITY e \"expanded\">]><a><b>&e;</b></a>");
                Assert.IsFalse(feed.TakePending(1).Any(xml => xml.InnerText.Contains("expanded")));
                Assert.AreEqual(1, feed.Monitor.Received);
            }
        }

        [TestMethod]
        public void Capture_WritesOneJsonObjectPerLine()
        {
            var capture = new MetadataCapture(directory);
            using (var feed = new MetadataFeed(capture))
            {
                Receive(feed, "<a><b>\"quoted\" \\ line1\nline2 \u00e9</b></a>");
                Receive(feed, "<cut");
                Assert.IsNull(capture.Error);
            }
            var lines = File.ReadAllLines(capture.FilePath);
            Assert.AreEqual(2, lines.Length);
            StringAssert.Matches(lines[0], new Regex("^\\{\"time\":\"\\d{4}-\\d\\d-\\d\\dT[0-9:.]+Z\",\"xml\":\".*\"\\}$"));
            StringAssert.Contains(lines[0], "\\\"quoted\\\" \\\\ line1\\nline2 \u00e9");
            StringAssert.Contains(lines[1], "\"text\":\"<cut\"");
        }

        [TestMethod]
        public void Captures_NeverReplaceEachOther()
        {
            var captures = Enumerable.Range(0, 3).Select(i => new MetadataCapture(directory)).ToArray();
            foreach (var capture in captures)
            {
                capture.WriteDropped(DateTime.UtcNow, "x");
                capture.Dispose();
            }
            Assert.AreEqual(3, captures.Select(c => c.FilePath).Distinct().Count());
            Assert.AreEqual(3, Directory.GetFiles(directory).Length);
        }

        [TestMethod]
        public void StatusView_ShowsCountsTopicsAndDocuments()
        {
            Exception error = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using (var feed = new MetadataFeed(null))
                    {
                        Receive(feed, Event("tns1:A/B", "door", "true"));
                        var documents = 0;
                        var view = new MetadataStatusView();
                        view.Show(feed, xml => ++documents).Dispose();
                        var parts = ((StackPanel)view.Content).Children;
                        StringAssert.Contains(((TextBlock)parts[0]).Text, "1 received");
                        Assert.AreEqual(1, ((ListView)((Expander)parts[1]).Content).Items.Count);
                        Assert.AreEqual(1, documents);
                    }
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

        [TestMethod]
        public void Capture_WithoutData_CreatesNoFile()
        {
            new MetadataCapture(directory).Dispose();
            Assert.IsFalse(Directory.Exists(directory));
        }

        [TestMethod]
        public void CaptureThatFails_ReportsItAndTheStreamGoesOn()
        {
            Directory.CreateDirectory(directory);
            var file = Path.Combine(directory, "file");
            File.WriteAllText(file, "");
            using (var feed = new MetadataFeed(new MetadataCapture(file)))
            {
                Receive(feed, "<a><b/></a>");
                Receive(feed, "<a><b/></a>");
                Assert.AreEqual(2, feed.TakePending(10).Count);
                StringAssert.Contains(feed.StatusText, "Saving to disk has stopped");
            }
        }
    }
}
