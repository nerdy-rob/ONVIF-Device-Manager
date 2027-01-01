using System;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using odm.ui.activities;

namespace odm.tests
{
    /// <summary>What the certificate page shows of a camera's certificate (a made-up, self-signed one).</summary>
    [TestClass]
    public class CertificateDescrTests
    {
        const string Pem = "-----BEGIN CERTIFICATE-----\nMIIDGzCCAgOgAwIBAgIEEjSrzTANBgkqhkiG9w0BAQsFADAlMRQwEgYDVQQDDAtU\nZXN0IGNhbWVyYTENMAsGA1UECgwEVGVzdDAeFw0yNzAxMDExMTQzNTJaFw00NjEy\nMjcxMTQzNTJaMCUxFDASBgNVBAMMC1Rlc3QgY2FtZXJhMQ0wCwYDVQQKDARUZXN0\nMIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAnw7j11NApHsLmBlh/QrZ\nG/XVS74GLialvPf1hIlcv1YrZ243VjmZoIr0hZJ+VcdofPzhk/2c2dsUsrciBO0W\n1/CBAV++kapNswKuhoSV/RaLggtb36A5agnb2IMD7crT24wSNocTx+UWVNrNbVCU\ns/p25Z9DJo5VFCsWt9CFMV9gEO2MpELVasWdtvaHp/6s/0zhDleeWHBECBe+ouIE\nARRV+fCztntkf20wxGcZV+3UmRtW6NRJZ/yimO/QeC+GlGIkDlrQZgiqnxj4Pvgi\nL3gaEvNPjt6Sl7KWt2wayLz2f7Cv/73Bg/D8Dff4Lshwii4PqbYk4gj7K19G/iZL\n6QIDAQABo1MwUTAdBgNVHQ4EFgQUz/OS1pb3Tubb5PoUg/dERWQqrj0wHwYDVR0j\nBBgwFoAUz/OS1pb3Tubb5PoUg/dERWQqrj0wDwYDVR0TAQH/BAUwAwEB/zANBgkq\nhkiG9w0BAQsFAAOCAQEAMHbM2nHwmLqzz3E2G+Yq0bCUyvRkQh34NaJr5Q/re0lN\n0N8tJIbouUs+L6Yd9I1V+6tqNPXG+RwmbuGX0ySuQMRqXPUbZJjwR8ANcyox/bcp\nfNLHx9uMehq1xJFPxkjbnw55KXmJHQe35qjBK7yRrYvNXczsRy6GERETWNhehr5u\nTehyYKB3duHV64uLHXb5q+1A3hcSS5GkiXu9TKa2nFRPPKTLWeseBj5H836wLRLv\ntq4SkbhvRr/d59N2m1VCwujo+NV7Jy5Ph3Z8a+Z+dUg99isdGPPvdPW8fNsGmnxZ\nCvDeyxqlTIw54q8QQBivIXCEgtS+XtJGBMJfq32iyA==\n-----END CERTIFICATE-----\n";

        static void Check(byte[] data)
        {
            var shown = new CertificatesView.CertificateDescr(CertificatesView.Certificate.Create(cid: "cid", data: data, enabled: true));
            Assert.AreEqual("1234ABCD", shown.CommonName);
            Assert.AreEqual("CN: Test camera", shown.Subscriber);
            StringAssert.Contains(shown.FromTo, " - ");
            StringAssert.Contains(shown.ToString(), "Test camera");
        }

        [TestMethod]
        public void ReadsPem()
        {
            Check(Encoding.ASCII.GetBytes(Pem));
        }

        [TestMethod]
        public void ReadsBinary()
        {
            Check(Convert.FromBase64String(string.Concat(Pem.Split('\n').Where(l => !l.StartsWith("-----")))));
        }
    }
}
