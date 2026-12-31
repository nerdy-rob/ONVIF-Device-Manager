using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.player;

namespace odm.tests
{
    /// <summary>
    /// MetadataFramer joins RTP packets into complete metadata documents: a document ends at the
    /// packet with the marker bit, and an incomplete one is never delivered.
    /// </summary>
    [TestClass]
    public class MetadataFramerTests
    {
        readonly List<string> frames = new List<string>();
        MetadataFramer framer;

        [TestInitialize]
        public void Setup()
        {
            framer = new MetadataFramer(stream => frames.Add(new StreamReader(stream, Encoding.UTF8).ReadToEnd()));
        }

        void Send(int seqNum, byte[] payload, bool marker)
        {
            var buffer = Marshal.AllocHGlobal(Math.Max(1, payload.Length));
            try
            {
                Marshal.Copy(payload, 0, buffer, payload.Length);
                framer.ProcessMetadata(buffer, payload.Length, marker, seqNum);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }

        void Send(int seqNum, string payload, bool marker)
        {
            Send(seqNum, Encoding.UTF8.GetBytes(payload), marker);
        }

        /// <summary>Ends the frame that was under way on connecting, so that the next packet starts a frame.</summary>
        void Synchronize(int seqNum)
        {
            Send(seqNum, "tail", true);
            Assert.AreEqual(0, frames.Count);
        }

        void AssertFrames(params string[] expected)
        {
            CollectionAssert.AreEqual(expected, frames);
        }

        [TestMethod]
        public void SinglePacketFrames_AreDeliveredOneByOne()
        {
            Synchronize(9);
            Send(10, "<a/>", true);
            Send(11, "<b/>", true);
            AssertFrames("<a/>", "<b/>");
        }

        [TestMethod]
        public void MultiPacketFrame_IsDeliveredOnceAndOnlyAtTheMarker()
        {
            Synchronize(9);
            Send(10, "<a>", false);
            Send(11, "text", false);
            AssertFrames();
            Send(12, "</a>", true);
            AssertFrames("<a>text</a>");
        }

        [TestMethod]
        public void ShortFrameAfterLongFrame_HasNoLeftoverBytes()
        {
            Synchronize(9);
            Send(10, "<long>", false);
            Send(11, "</long>", true);
            Send(12, "<b/>", true);
            AssertFrames("<long></long>", "<b/>");
        }

        [TestMethod]
        public void LargeDocument_SplitInsideCharacters_Parses()
        {
            var text = string.Concat(Enumerable.Repeat("d\u00e9tection \u4eba ", 20000));
            var bytes = Encoding.UTF8.GetBytes("<m>" + text + "</m>");
            XmlDocument xml = null;
            framer = new MetadataFramer(stream => { xml = new XmlDocument(); xml.Load(stream); });
            Send(0, "tail", true);
            var seqNum = 1;
            for (var offset = 0; offset < bytes.Length; offset += 1400)
            {
                var size = Math.Min(1400, bytes.Length - offset);
                Send(seqNum++, bytes.Skip(offset).Take(size).ToArray(), offset + size == bytes.Length);
            }
            Assert.IsNotNull(xml);
            Assert.AreEqual(text, xml.DocumentElement.InnerText);
        }

        [TestMethod]
        public void LostMiddlePacket_DiscardsThatFrameOnly()
        {
            Synchronize(9);
            Send(10, "<a>", false);
            Send(12, "</a>", true);
            Send(13, "<b/>", true);
            AssertFrames("<b/>");
        }

        [TestMethod]
        public void PacketsAfterALoss_AreSkippedUntilTheMarker()
        {
            Synchronize(9);
            Send(10, "<a>", false);
            Send(12, "2", false);
            Send(13, "3", false);
            Send(14, "</a>", true);
            Send(15, "<b>", false);
            Send(16, "</b>", true);
            AssertFrames("<b></b>");
        }

        [TestMethod]
        public void LostMarkerPacket_DoesNotJoinTwoFrames()
        {
            Synchronize(9);
            Send(10, "<a>", false);
            // 11, the end of <a>, is lost
            Send(12, "<b>", false);
            Send(13, "</b>", true);
            Send(14, "<c/>", true);
            AssertFrames("<c/>");
        }

        [TestMethod]
        public void LostFirstPacket_DiscardsTheRestOfTheFrame()
        {
            Synchronize(9);
            // 10, the start of <a>, is lost
            Send(11, "</a>", true);
            Send(12, "<b/>", true);
            AssertFrames("<b/>");
        }

        [TestMethod]
        public void StartingMidFrame_SkipsToTheNextFrame()
        {
            Send(500, "middle", false);
            Send(501, "end", true);
            Send(502, "<a/>", true);
            AssertFrames("<a/>");
        }

        [TestMethod]
        public void NewSequenceAfterReconnect_SkipsToTheNextFrame()
        {
            Synchronize(9);
            Send(10, "<a>", false);
            Send(40000, "end", true);
            Send(40001, "<b/>", true);
            AssertFrames("<b/>");
        }

        [TestMethod]
        public void SequenceWraparound_IsNotALoss()
        {
            Synchronize(65533);
            Send(65534, "<a>", false);
            Send(65535, "1", false);
            Send(0, "2", false);
            Send(1, "</a>", true);
            AssertFrames("<a>12</a>");
        }

        [TestMethod]
        public void SequenceWraparound_LossIsStillDetected()
        {
            Synchronize(65534);
            Send(65535, "<a>", false);
            // 0 is lost
            Send(1, "</a>", true);
            Send(2, "<b/>", true);
            AssertFrames("<b/>");
        }

        [TestMethod]
        public void FrameOfExactlyTheLimit_IsDelivered()
        {
            Synchronize(9);
            Send(10, new byte[MetadataFramer.MaxFrameSize - 1], false);
            Send(11, new byte[1], true);
            Assert.AreEqual(1, frames.Count);
            Assert.AreEqual(MetadataFramer.MaxFrameSize, frames[0].Length);
        }

        [TestMethod]
        public void OversizedFrame_IsDiscardedUpToItsMarker()
        {
            Synchronize(9);
            Send(10, new byte[MetadataFramer.MaxFrameSize], false);
            Send(11, new byte[1], false);
            Send(12, "end", true);
            Send(13, "<b/>", true);
            AssertFrames("<b/>");
        }

        [TestMethod]
        public void FrameOversizedByItsMarkerPacket_IsDiscarded()
        {
            Synchronize(9);
            Send(10, new byte[MetadataFramer.MaxFrameSize], false);
            Send(11, new byte[1], true);
            Send(12, "<b/>", true);
            AssertFrames("<b/>");
        }

        [TestMethod]
        public void EmptyFrame_IsNotDelivered()
        {
            Synchronize(9);
            Send(10, "", true);
            Send(11, "<b/>", true);
            AssertFrames("<b/>");
        }

        [TestMethod]
        public void EmptyPacketsWithinAFrame_AreHarmless()
        {
            Synchronize(9);
            Send(10, "", false);
            Send(11, "<a/>", false);
            Send(12, "", true);
            AssertFrames("<a/>");
        }

        [TestMethod]
        public void DiscardedFrames_AreReportedOnceWithTheReason()
        {
            var reasons = new List<MetadataDropReason>();
            framer = new MetadataFramer(stream => { }, reasons.Add);
            Synchronize(9);
            Send(10, "<a>", false);
            Send(12, "2", false);
            Send(13, "</a>", true);
            Send(14, new byte[MetadataFramer.MaxFrameSize], false);
            Send(15, new byte[1], false);
            Send(16, "end", true);
            CollectionAssert.AreEqual(new[] { MetadataDropReason.PacketLost, MetadataDropReason.TooLarge }, reasons);
        }

        [TestMethod]
        public void ExceptionInTheCallback_DoesNotStopLaterFrames()
        {
            var calls = 0;
            framer = new MetadataFramer(stream => { calls++; throw new InvalidOperationException(); });
            Send(9, "tail", true);
            Send(10, "<a/>", true);
            Send(11, "<b/>", true);
            Assert.AreEqual(2, calls);
        }
    }
}
