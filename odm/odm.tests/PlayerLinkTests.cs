using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.player;

namespace odm.tests
{
    /// <summary>What the app and its player process tell each other.</summary>
    [TestClass]
    public class PlayerLinkTests
    {
        static PlayerMessage Pass(PlayerMessage message)
        {
            var stream = new MemoryStream();
            new PlayerLink(stream).Send(message);
            stream.Position = 0;
            var link = new PlayerLink(stream);
            var read = link.Read();
            Assert.IsNull(link.Read(), "something is left over");
            return read;
        }

        [TestMethod]
        public void Play_KeepsEverythingAboutTheStream()
        {
            var buffer = new VideoBuffer(640, 480, PixFrmt.bgra32);
            var task = Pass(new PlayerMessage { kind = PlayerMessageKind.Play, task = new PlayerTask {
                videoBuffer = buffer, wantsMetadata = true,
                mediaStreamInfo = new MediaStreamInfo("rtsp://192.0.2.1/live", MediaStreamInfo.Transport.Http, new UserNameToken("user", "p\u00e4ss \"1\""))
            } }).task;
            Assert.AreEqual(buffer.name, task.videoBuffer.name);
            Assert.AreEqual(640, task.videoBuffer.width);
            Assert.AreEqual(480, task.videoBuffer.height);
            Assert.AreEqual(buffer.stride, task.videoBuffer.stride);
            Assert.IsTrue(task.videoBuffer.pixelFormat == PixFrmt.bgra32);
            Assert.IsTrue(task.wantsMetadata);
            Assert.AreEqual("rtsp://192.0.2.1/live", task.mediaStreamInfo.url);
            Assert.AreEqual(MediaStreamInfo.Transport.Http, task.mediaStreamInfo.transport);
            Assert.AreEqual("user", task.mediaStreamInfo.userNameToken.userName);
            Assert.AreEqual("p\u00e4ss \"1\"", task.mediaStreamInfo.userNameToken.password);
        }

        [TestMethod]
        public void Play_WithoutPictureAndLogin()
        {
            var task = Pass(new PlayerMessage { kind = PlayerMessageKind.Play, task = new PlayerTask { mediaStreamInfo = new MediaStreamInfo("rtsp://192.0.2.1/") } }).task;
            Assert.IsNull(task.videoBuffer);
            Assert.IsFalse(task.wantsMetadata);
            Assert.IsNull(task.mediaStreamInfo.userNameToken);
        }

        [TestMethod]
        public void Metadata_KeepsThePacket()
        {
            var m = Pass(new PlayerMessage { kind = PlayerMessageKind.Metadata, flag = true, number = 65535, data = new byte[] { 1, 0, 255 } });
            Assert.AreEqual(PlayerMessageKind.Metadata, m.kind);
            Assert.IsTrue(m.flag);
            Assert.AreEqual(65535, m.number);
            CollectionAssert.AreEqual(new byte[] { 1, 0, 255 }, m.data);
        }

        [TestMethod]
        public void Read_ABrokenOffMessageIsTheEnd()
        {
            var stream = new MemoryStream();
            new PlayerLink(stream).Send(new PlayerMessage { kind = PlayerMessageKind.Metadata, data = new byte[100] });
            stream.SetLength(50);
            stream.Position = 0;
            Assert.IsNull(new PlayerLink(stream).Read());
        }
    }
}
