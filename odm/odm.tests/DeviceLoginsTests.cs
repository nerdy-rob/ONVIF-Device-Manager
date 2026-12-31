using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.core;
using odm.ui.views;

namespace odm.tests
{
    /// <summary>
    /// Tests for logins that belong to one device. The singleton CredentialStore is pointed at
    /// a temp file, as in CredentialStoreTests.
    /// </summary>
    [TestClass]
    public class DeviceLoginsTests
    {
        static readonly Uri CameraA = new Uri("http://192.168.0.10/onvif/device_service");
        static readonly Uri CameraB = new Uri("http://192.168.0.11/onvif/device_service");
        static readonly Account Own = new Account { Name = "own", Password = "own-secret" };

        CredentialStore _store;
        object _savedPath;
        string _tempDir;
        string _path;

        static FieldInfo Field(string name)
        {
            var field = typeof(CredentialStore).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
            Assert.IsNotNull(field, name + " field not found");
            return field;
        }

        [TestInitialize]
        public void Setup()
        {
            _store = CredentialStore.Instance;
            _tempDir = Path.Combine(Path.GetTempPath(), "odm.tests_dl_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
            _path = Path.Combine(_tempDir, "credentials.dat");
            _savedPath = Field("_storePath").GetValue(_store);
            Field("_storePath").SetValue(_store, _path);
            Field("_credentials").SetValue(_store, new List<Account>());
            Field("_deviceAccounts").SetValue(_store, new List<DeviceAccount>());
        }

        [TestCleanup]
        public void Cleanup()
        {
            Field("_credentials").SetValue(_store, new List<Account>());
            Field("_deviceAccounts").SetValue(_store, new List<DeviceAccount>());
            Field("_storePath").SetValue(_store, _savedPath);
            try { Directory.Delete(_tempDir, true); } catch { }
        }

        /// <summary>Reads the store back from disk, as a restart of ODM would.</summary>
        void Reload()
        {
            Field("_deviceAccounts").SetValue(_store, new List<DeviceAccount>());
            var load = typeof(CredentialStore).GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Instance);
            Field("_credentials").SetValue(_store, load.Invoke(_store, null));
        }

        static List<NetworkCredential> Shared()
        {
            return new List<NetworkCredential> { new NetworkCredential("shared", "shared-secret"), null };
        }

        [TestMethod]
        public void KeyFor_UsesHostAndPort()
        {
            Assert.AreEqual("192.168.0.10:80", DeviceLogins.KeyFor(CameraA));
            Assert.AreEqual("camera.local:443", DeviceLogins.KeyFor(new Uri("https://Camera.LOCAL/onvif")));
            Assert.AreNotEqual(
                DeviceLogins.KeyFor(new Uri("http://10.0.0.1:8001/")),
                DeviceLogins.KeyFor(new Uri("http://10.0.0.1:8002/")));
            Assert.IsNull(DeviceLogins.KeyFor(new Uri("onvif/device_service", UriKind.Relative)));
            Assert.IsNull(DeviceLogins.KeyFor(null));
        }

        [TestMethod]
        public void OwnLogin_SurvivesRestart_AndLeavesSharedLoginsAlone()
        {
            _store.Add(new Account { Name = "shared", Password = "s" });
            DeviceLogins.Set(new[] { CameraA }, Own);

            Reload();

            Assert.AreEqual(Own, DeviceLogins.Find(new[] { CameraA }));
            Assert.IsTrue(DeviceLogins.Find(new[] { CameraB }).IsAnonymous);
            Assert.AreEqual("shared", _store.GetAll().Single().Name);
        }

        [TestMethod]
        public void ChangingSharedLogins_KeepsOwnLogin()
        {
            DeviceLogins.Set(new[] { CameraA }, Own);
            _store.SetAll(new List<Account>());
            Reload();
            Assert.AreEqual(Own, DeviceLogins.Find(new[] { CameraA }));
        }

        [TestMethod]
        public void PasswordIsNotReadableInTheFile()
        {
            DeviceLogins.Set(new[] { CameraA }, Own);
            string raw = Encoding.UTF8.GetString(File.ReadAllBytes(_path));
            Assert.IsFalse(raw.Contains("own-secret"));
            Assert.IsFalse(raw.Contains("192.168.0.10"));
        }

        [TestMethod]
        public void FileFromBeforePerDeviceLogins_StillLoads()
        {
            const string xml = "<?xml version=\"1.0\" encoding=\"utf-16\"?><Credentials><Items>"
                + "<Account><Password>p</Password><Name>old</Name></Account></Items></Credentials>";
            File.WriteAllBytes(_path, ProtectedData.Protect(
                Encoding.UTF8.GetBytes(xml), null, DataProtectionScope.CurrentUser));

            Reload();

            Assert.AreEqual("old", _store.GetAll().Single().Name);
            Assert.IsTrue(DeviceLogins.Find(new[] { CameraA }).IsAnonymous);
            DeviceLogins.Set(new[] { CameraA }, Own); // must not fail on a null list
            Assert.AreEqual(Own, DeviceLogins.Find(new[] { CameraA }));
        }

        [TestMethod]
        public void SettingAgain_Replaces_AndEmptyNameRemoves()
        {
            DeviceLogins.Set(new[] { CameraA }, Own);
            DeviceLogins.Set(new[] { CameraA }, new Account { Name = "own", Password = "changed" });
            Assert.AreEqual("changed", DeviceLogins.Find(new[] { CameraA }).Password);

            DeviceLogins.Set(new[] { CameraA }, Account.Anonymous);
            Reload();
            Assert.IsTrue(DeviceLogins.Find(new[] { CameraA }).IsAnonymous);
        }

        [TestMethod]
        public void DeviceWithSeveralAddresses_IsFoundByAnyOfThem()
        {
            DeviceLogins.Set(new[] { CameraA, CameraB }, Own);
            Assert.AreEqual(Own, DeviceLogins.Find(new[] { CameraB }));
        }

        [TestMethod]
        public void Candidates_OwnLoginOnly_NeverSharedOnes()
        {
            DeviceLogins.Set(new[] { CameraA }, Own);

            var creds = DeviceLogins.Candidates(new[] { CameraA }, Shared);
            Assert.AreEqual(1, creds.Count);
            Assert.AreEqual("own", creds[0].UserName);
            Assert.AreEqual("own-secret", creds[0].Password);

            var others = DeviceLogins.Candidates(new[] { CameraB }, Shared);
            CollectionAssert.AreEqual(new[] { "shared", null }, others.Select(c => c == null ? null : c.UserName).ToArray());
        }

        [TestMethod]
        public void CredentialConversion_RoundTrips_AndNullIsAnonymous()
        {
            Assert.AreEqual(Own, DeviceLogins.ToAccount(DeviceLogins.ToNetworkCredential(Own)));
            Assert.IsNull(DeviceLogins.ToNetworkCredential(Account.Anonymous));
            Assert.IsTrue(DeviceLogins.ToAccount(null).IsAnonymous);
        }

        [TestMethod]
        public void DialogValidation()
        {
            Assert.IsNull(ManualUri.GetError("http://192.168.0.1/onvif/device_service", "", ""));
            Assert.IsNull(ManualUri.GetError("http://192.168.0.1/onvif/device_service", "admin", ""));
            Assert.IsNotNull(ManualUri.GetError("http://192.168.0.1/onvif/device_service", "", "secret"));
            Assert.IsNotNull(ManualUri.GetError("192.168.0.1", "", ""));
            Assert.IsNotNull(ManualUri.GetError("", "", ""));
            Assert.IsNotNull(ManualUri.GetError(null, null, null));
        }
    }
}
