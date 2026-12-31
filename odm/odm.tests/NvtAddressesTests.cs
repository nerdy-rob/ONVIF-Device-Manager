using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.core;

namespace odm.tests
{
    /// <summary>IPv4 is used whenever a camera has it, IPv6 only when there is nothing else.</summary>
    [TestClass]
    public class NvtAddressesTests
    {
        static readonly Uri LinkLocal = new Uri("http://[fe80::1234:5678]/onvif/device_service");
        static readonly Uri Global = new Uri("http://[2001:db8::1]/onvif/device_service");
        static readonly Uri IPv4 = new Uri("http://192.0.2.10/onvif/device_service");
        static readonly Uri Named = new Uri("http://camera.local/onvif/device_service");

        [TestMethod]
        public void IPv4First_MovesIPv6ToTheEndAndKeepsTheRestInOrder()
        {
            CollectionAssert.AreEqual(new[] { IPv4, Named, LinkLocal, Global },
                NvtAddresses.IPv4First(new[] { LinkLocal, IPv4, Global, Named }));
        }

        [TestMethod]
        public void ToShow_HasIPv6OnlyIfThereIsNothingElse()
        {
            CollectionAssert.AreEqual(new[] { IPv4 }, NvtAddresses.ToShow(new[] { LinkLocal, IPv4 }));
            CollectionAssert.AreEqual(new[] { LinkLocal }, NvtAddresses.ToShow(new[] { LinkLocal }));
        }

        [TestMethod]
        public void Replaces_IPv6AnswerDoesNotReplaceIPv4()
        {
            Assert.IsFalse(NvtAddresses.Replaces(new[] { IPv4 }, new[] { LinkLocal }));
            Assert.IsTrue(NvtAddresses.Replaces(new[] { LinkLocal }, new[] { IPv4 }));
            Assert.IsTrue(NvtAddresses.Replaces(new[] { LinkLocal }, new[] { Global }));
            Assert.IsTrue(NvtAddresses.Replaces(new[] { IPv4 }, new[] { Named }));
            Assert.IsFalse(NvtAddresses.Replaces(new[] { IPv4 }, new[] { IPv4 }));
        }
    }
}
