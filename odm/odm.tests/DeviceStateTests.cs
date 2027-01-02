using System;
using System.ServiceModel;
using System.ServiceModel.Security;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.core;

namespace odm.tests
{
    /// <summary>What the device list says about a device that didn't open.</summary>
    [TestClass]
    public class DeviceStateTests
    {
        static FaultException Fault(string subcode, string reason)
        {
            return new FaultException(new FaultReason(reason),
                new FaultCode("Sender", new FaultCode(subcode, "http://www.onvif.org/ver10/error")), "");
        }

        [TestMethod]
        public void NotAuthorizedFault_IsLoginRefused_WhateverTheText()
        {
            Assert.AreEqual(DeviceState.LoginRefused, DeviceStates.ForError(Fault("NotAuthorized", "Нет доступа")));
        }

        [TestMethod]
        public void RefusedSecurityToken_IsLoginRefused_WithoutACode()
        {
            Assert.AreEqual(DeviceState.LoginRefused, DeviceStates.ForError(new FaultException("The security token could not be authenticated or authorized.")));
        }

        [TestMethod]
        public void RefusalInsideAnotherError_IsLoginRefused()
        {
            var err = new AggregateException(new InvalidOperationException("outer", new MessageSecurityException("401")));
            Assert.AreEqual(DeviceState.LoginRefused, DeviceStates.ForError(err));
        }

        [TestMethod]
        public void OtherFault_IsFailed_NotALoginProblem()
        {
            Assert.AreEqual(DeviceState.Failed, DeviceStates.ForError(Fault("ActionNotSupported", "Optional action not implemented")));
        }

        [TestMethod]
        public void NoAnswer_IsUnreachable()
        {
            Assert.AreEqual(DeviceState.Unreachable, DeviceStates.ForError(new TimeoutException()));
            Assert.AreEqual(DeviceState.Unreachable, DeviceStates.ForError(new EndpointNotFoundException("nobody there")));
        }

        [TestMethod]
        public void ARefusalIsKept_WhenALaterLoginFailsOtherwise()
        {
            Assert.AreEqual(DeviceState.LoginRefused, DeviceStates.Combine(DeviceState.LoginRefused, DeviceState.Unreachable));
            Assert.AreEqual(DeviceState.LoginRefused, DeviceStates.Combine(DeviceState.Unreachable, DeviceState.LoginRefused));
            Assert.AreEqual(DeviceState.Unreachable, DeviceStates.Combine(DeviceState.Checking, DeviceState.Unreachable));
        }

        [TestMethod]
        public void DetailIsTheErrorsOwnWordsOnOneLine()
        {
            Assert.AreEqual("Unknown Error", DeviceStates.Detail(new AggregateException(Fault("Receiver", "Unknown\r\n  Error"))));
            Assert.AreEqual(201, DeviceStates.Detail(new Exception(new string('x', 500))).Length);
        }
    }
}
