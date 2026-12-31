using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Serialization;
using utils;

namespace odm.ui.core
{
    /// <summary>
    /// Encrypted persistent storage for credential pairs.
    /// Uses DPAPI (ProtectedData) with CurrentUser scope — credentials are
    /// bound to the current Windows user and machine.
    /// </summary>
    public sealed class CredentialStore
    {
        static readonly CredentialStore _instance = new CredentialStore();
        public static CredentialStore Instance { get { return _instance; } }

        readonly string _storePath = AppDefaults.ConfigFolderPath + "credentials.dat";
        readonly string _legacyPath = AppDefaults.ConfigFolderPath + "account.def.xml";

        List<Account> _credentials;
        List<DeviceAccount> _deviceAccounts = new List<DeviceAccount>();

        private CredentialStore()
        {
            _credentials = Load();
        }

        /// <summary>Returns a copy of all stored credentials.</summary>
        public IList<Account> GetAll()
        {
            return _credentials.AsReadOnly();
        }

        /// <summary>Safe log summary — never includes passwords.</summary>
        public string RedactedSummary() => $"{_credentials.Count} credential(s) stored";

        public void Add(Account account)
        {
            _credentials.Add(account);
            Save();
        }

        public void Remove(int index)
        {
            _credentials.RemoveAt(index);
            Save();
        }

        public void Update(int index, Account account)
        {
            _credentials[index] = account;
            Save();
        }

        public void SetAll(List<Account> credentials)
        {
            _credentials = new List<Account>(credentials);
            Save();
        }

        // ------------------------------------------------------------------ //
        // Logins that belong to one device (see DeviceLogins)                 //
        // ------------------------------------------------------------------ //

        /// <summary>Returns the login stored for this address, or Account.Anonymous.</summary>
        public Account GetDeviceAccount(string address)
        {
            var found = _deviceAccounts.Find(d => d.Address == address);
            return found == null
                ? Account.Anonymous
                : new Account { Name = found.Name, Password = found.Password };
        }

        /// <summary>
        /// Stores one login for all the given addresses. An empty user name removes it.
        /// </summary>
        public void SetDeviceAccount(ICollection<string> addresses, Account account)
        {
            _deviceAccounts.RemoveAll(d => addresses.Contains(d.Address));
            if (account.Name != string.Empty)
            {
                foreach (var address in addresses)
                    _deviceAccounts.Add(new DeviceAccount { Address = address, Name = account.Name, Password = account.Password });
            }
            Save();
        }

        // ------------------------------------------------------------------ //
        // Serialization helpers                                               //
        // ------------------------------------------------------------------ //

        [XmlRootAttribute(ElementName = "Credentials", IsNullable = false)]
        public class CredentialList
        {
            public List<Account> Items { get; set; }
            /// <summary>Absent in files written before per-device logins existed.</summary>
            public List<DeviceAccount> Devices { get; set; }
            public CredentialList()
            {
                Items = new List<Account>();
                Devices = new List<DeviceAccount>();
            }
        }

        private List<Account> Load()
        {
            _deviceAccounts = new List<DeviceAccount>();

            // Try encrypted store first
            if (File.Exists(_storePath))
            {
                try
                {
                    byte[] cipherBytes = File.ReadAllBytes(_storePath);
                    byte[] plainBytes = ProtectedData.Unprotect(cipherBytes, null, DataProtectionScope.CurrentUser);
                    string xml = Encoding.UTF8.GetString(plainBytes);

                    var serializer = new XmlSerializer(typeof(CredentialList));
                    using (var reader = new StringReader(xml))
                    {
                        var list = (CredentialList)serializer.Deserialize(reader);
                        _deviceAccounts = list.Devices ?? new List<DeviceAccount>();
                        return list.Items ?? new List<Account>();
                    }
                }
                catch (Exception err)
                {
                    dbg.Error(err);
                    // Fall through to migration attempt
                }
            }

            // Migrate from legacy plain-XML account.def.xml
            if (File.Exists(_legacyPath))
            {
                try
                {
                    Account legacy;
                    var legacySerializer = new XmlSerializer(typeof(Account));
                    using (var sr = File.OpenText(_legacyPath))
                    {
                        legacy = (Account)legacySerializer.Deserialize(sr);
                    }

                    var migrated = new List<Account>();
                    if (!legacy.IsAnonymous)
                        migrated.Add(legacy);

                    // Persist to new encrypted store before touching the old file
                    var credList = new CredentialList { Items = migrated };
                    SaveInternal(credList);

                    // Only delete old file after successful write
                    File.Delete(_legacyPath);

                    return migrated;
                }
                catch (Exception err)
                {
                    dbg.Error(err);
                }
            }

            return new List<Account>();
        }

        private void Save()
        {
            var credList = new CredentialList { Items = _credentials, Devices = _deviceAccounts };
            SaveInternal(credList);
        }

        private void SaveInternal(CredentialList credList)
        {
            try
            {
                var serializer = new XmlSerializer(typeof(CredentialList));
                var sb = new StringBuilder();
                using (var writer = new StringWriter(sb))
                {
                    serializer.Serialize(writer, credList);
                }

                byte[] plainBytes = Encoding.UTF8.GetBytes(sb.ToString());
                byte[] cipherBytes = ProtectedData.Protect(plainBytes, null, DataProtectionScope.CurrentUser);

                // Write atomically via temp file to avoid corruption on crash (R4 mitigation)
                string tempPath = _storePath + ".tmp";
                File.WriteAllBytes(tempPath, cipherBytes);
                if (File.Exists(_storePath))
                    File.Delete(_storePath);
                File.Move(tempPath, _storePath);
            }
            catch (Exception err)
            {
                dbg.Error(err);
            }
        }
    }
}
