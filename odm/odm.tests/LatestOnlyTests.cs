using System;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.core;

namespace odm.tests
{
    [TestClass]
    public class LatestOnlyTests
    {
        readonly List<string> sent = new List<string>();
        Action ended;
        LatestOnly<string> Create()
        {
            return new LatestOnly<string>((c, done) => { sent.Add(c); ended = done; });
        }

        [TestMethod]
        public void StopWaitsForTheMove()
        {
            var x = Create();
            x.Set("move"); x.Set("stop");
            CollectionAssert.AreEqual(new[] { "move" }, sent);
            ended();
            CollectionAssert.AreEqual(new[] { "move", "stop" }, sent);
            ended(); x.Set("move");
            CollectionAssert.AreEqual(new[] { "move", "stop", "move" }, sent);
        }

        [TestMethod]
        public void OnlyTheNewestWaitingCommandIsSent()
        {
            var x = Create();
            x.Set("left"); x.Set("stop"); x.Set("right"); x.Set("stop again");
            ended(); ended();
            CollectionAssert.AreEqual(new[] { "left", "stop again" }, sent);
        }

        [TestMethod]
        public void CommandsThatEndAtOnceAreAllSent()
        {
            var x = new LatestOnly<string>((c, done) => { sent.Add(c); done(); });
            x.Set("move"); x.Set("stop");
            CollectionAssert.AreEqual(new[] { "move", "stop" }, sent);
        }
    }
}
