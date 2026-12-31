using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using Microsoft.Practices.Unity;
using odm.core;

namespace odm.ui.core
{
    /// <summary>A login that belongs to one device, stored in the encrypted CredentialStore.</summary>
    public class DeviceAccount
    {
        /// <summary>"host:port" in lower case, see DeviceLogins.KeyFor.</summary>
        public string Address { get; set; }
        public string Name { get; set; }
        public string Password { get; set; }
    }

    /// <summary>
    /// Logins that apply to a single device instead of the shared credential list.
    /// </summary>
    public static class DeviceLogins
    {
        /// <summary>
        /// Address a login is stored under. The port is part of it, so devices that share
        /// an IP address behind NAT keep separate logins. Null if the URI has no host.
        /// </summary>
        public static string KeyFor(Uri uri)
        {
            if (uri == null || !uri.IsAbsoluteUri || string.IsNullOrEmpty(uri.Host))
                return null;
            return uri.Host.ToLowerInvariant() + ":" + uri.Port;
        }

        public static List<string> KeysFor(IEnumerable<Uri> uris)
        {
            return (uris ?? Enumerable.Empty<Uri>())
                .Select(KeyFor).Where(k => k != null).Distinct().ToList();
        }

        /// <summary>The device's own login, or Anonymous if it uses the shared logins.</summary>
        public static Account Find(IEnumerable<Uri> uris)
        {
            foreach (var key in KeysFor(uris))
            {
                var account = CredentialStore.Instance.GetDeviceAccount(key);
                if (!account.IsAnonymous)
                    return account;
            }
            return Account.Anonymous;
        }

        /// <summary>Stores the device's own login. An empty user name removes it.</summary>
        public static void Set(IEnumerable<Uri> uris, Account account)
        {
            CredentialStore.Instance.SetDeviceAccount(KeysFor(uris), account);
        }

        /// <summary>
        /// Logins to try on a device, in order. A device with its own login gets only that one:
        /// sending it the shared logins too would disclose them and can lock the account.
        /// </summary>
        public static List<NetworkCredential> Candidates(IEnumerable<Uri> uris, Func<List<NetworkCredential>> shared)
        {
            var own = Find(uris);
            return own.IsAnonymous ? shared() : new List<NetworkCredential> { ToNetworkCredential(own) };
        }

        public static NetworkCredential ToNetworkCredential(Account account)
        {
            if (string.IsNullOrEmpty(account.Name))
                return null;
            return new NetworkCredential { UserName = account.Name, Password = account.Password };
        }

        public static Account ToAccount(NetworkCredential credential)
        {
            if (credential == null)
                return Account.Anonymous;
            return new Account { Name = credential.UserName, Password = credential.Password };
        }

        /// <summary>The login that the open session is using.</summary>
        public static Account ForSession(INvtSession session)
        {
            return session == null ? AccountManager.Instance.CurrentAccount : ToAccount(session.credentials);
        }

        /// <summary>The login used by the session registered in an activity's container.</summary>
        public static Account ForContainer(IUnityContainer container)
        {
            try
            {
                return ForSession(container.Resolve<INvtSession>());
            }
            catch (ResolutionFailedException)
            {
                return AccountManager.Instance.CurrentAccount;
            }
        }
    }
}
