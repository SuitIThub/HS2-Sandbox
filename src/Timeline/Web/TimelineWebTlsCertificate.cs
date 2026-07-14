using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using BepInEx;
using Org.BouncyCastle.Asn1.X509;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Operators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

namespace HS2SandboxPlugin
{
    /// <summary>Loads or creates a self-signed TLS certificate for the Timeline web UI.</summary>
    internal static class TimelineWebTlsCertificate
    {
        private const string PfxPassword = "timeline-web-tls";
        private const string CertAlias = "timeline-web";
        private static readonly string CertDir = Path.Combine(Paths.ConfigPath, "com.hs2.sandbox");
        private static readonly string PfxPath = Path.Combine(CertDir, "timeline_web_tls.pfx");
        private static readonly string MetaPath = Path.Combine(CertDir, "timeline_web_tls.meta.json");

        public static X509Certificate2 LoadOrCreate(TimelineWebTlsSettings tls, out bool created)
        {
            created = false;
            var hostnames = tls.GetEffectiveHostnames();
            string hostsKey = string.Join("|", hostnames);

            if (File.Exists(PfxPath) && File.Exists(MetaPath))
            {
                string meta = File.ReadAllText(MetaPath, Encoding.UTF8);
                string? savedHosts = ReadMetaHosts(meta);
                if (string.Equals(savedHosts, hostsKey, StringComparison.Ordinal))
                {
                    try
                    {
                        var loaded = FromPkcs12Bytes(File.ReadAllBytes(PfxPath));
                        if (loaded.HasPrivateKey)
                            return loaded;
                    }
                    catch (Exception ex)
                    {
                        SandboxServices.Log.LogWarning($"Timeline Web TLS: could not load cert ({ex.Message}); regenerating.");
                    }
                }
                else
                {
                    SandboxServices.Log.LogInfo("Timeline Web TLS: hostnames changed — regenerating certificate.");
                }
            }

            byte[] pfxBytes = CreatePkcs12Bytes(hostnames);
            SavePkcs12(pfxBytes, hostsKey);
            created = true;
            return FromPkcs12Bytes(pfxBytes);
        }

        /// <summary>
        /// Unity/Mono often rejects PKCS#12 via <see cref="X509Certificate2(byte[],string)"/>.
        /// Load with BouncyCastle and attach the RSA private key manually.
        /// </summary>
        private static X509Certificate2 FromPkcs12Bytes(byte[] pfxBytes)
        {
            Exception? last = null;
            try
            {
                return FromPkcs12WithBouncyCastle(pfxBytes);
            }
            catch (Exception ex)
            {
                last = ex;
            }

            foreach (X509KeyStorageFlags flags in new[]
                     {
                         X509KeyStorageFlags.Exportable | X509KeyStorageFlags.UserKeySet,
                         X509KeyStorageFlags.Exportable | X509KeyStorageFlags.MachineKeySet,
                         X509KeyStorageFlags.Exportable | X509KeyStorageFlags.PersistKeySet
                     })
            {
                try
                {
                    var cert = new X509Certificate2(pfxBytes, PfxPassword, flags);
                    if (cert.HasPrivateKey)
                        return cert;
                }
                catch (Exception ex)
                {
                    last = ex;
                }
            }

            throw new InvalidOperationException(
                "Timeline Web TLS: could not load PKCS#12 certificate.",
                last);
        }

        private static X509Certificate2 FromPkcs12WithBouncyCastle(byte[] pfxBytes)
        {
            var store = new Pkcs12StoreBuilder().Build();
            using (var ms = new MemoryStream(pfxBytes))
                store.Load(ms, PfxPassword.ToCharArray());

            if (!store.IsKeyEntry(CertAlias))
                throw new InvalidOperationException($"PFX missing key alias \"{CertAlias}\".");

            AsymmetricKeyEntry keyEntry = store.GetKey(CertAlias);
            X509CertificateEntry certEntry = store.GetCertificate(CertAlias);
            return ToRuntimeCertificate(certEntry.Certificate, keyEntry.Key);
        }

        private static X509Certificate2 ToRuntimeCertificate(
            Org.BouncyCastle.X509.X509Certificate bcCert,
            AsymmetricKeyParameter privateKey)
        {
            X509Certificate2 cert;
            try
            {
                cert = new X509Certificate2(bcCert.GetEncoded());
            }
            catch
            {
                byte[] exported = DotNetUtilities.ToX509Certificate(bcCert).Export(X509ContentType.Cert);
                cert = new X509Certificate2(exported);
            }

            if (privateKey is not RsaPrivateCrtKeyParameters rsaPrivate)
                throw new InvalidOperationException("Timeline Web TLS: expected RSA private key.");

            AttachPrivateKey(cert, rsaPrivate);
#pragma warning disable CS0618
            if (!cert.HasPrivateKey && cert.PrivateKey == null)
#pragma warning restore CS0618
                throw new InvalidOperationException("Timeline Web TLS: private key not attached.");
            return cert;
        }

        private static void AttachPrivateKey(X509Certificate2 cert, RsaPrivateCrtKeyParameters rsaPrivate)
        {
            try
            {
#pragma warning disable CS0618
                cert.PrivateKey = DotNetUtilities.ToRSA(rsaPrivate);
#pragma warning restore CS0618
                if (cert.HasPrivateKey) return;
            }
            catch { }

            var csp = new RSACryptoServiceProvider(2048);
            csp.ImportParameters(DotNetUtilities.ToRSAParameters(rsaPrivate));
#pragma warning disable CS0618
            cert.PrivateKey = csp;
#pragma warning restore CS0618
        }

        private static byte[] CreatePkcs12Bytes(IReadOnlyList<string> hostnames)
        {
            string primary = hostnames.FirstOrDefault(h => !string.Equals(h, "localhost", StringComparison.OrdinalIgnoreCase))
                ?? "localhost";

            var random = new SecureRandom();
            var keyPairGen = new RsaKeyPairGenerator();
            keyPairGen.Init(new KeyGenerationParameters(random, 2048));
            AsymmetricCipherKeyPair keyPair = keyPairGen.GenerateKeyPair();

            var certGen = new X509V3CertificateGenerator();
            var subject = new X509Name("CN=" + primary);
            certGen.SetIssuerDN(subject);
            certGen.SetSubjectDN(subject);
            certGen.SetNotBefore(DateTime.UtcNow.AddDays(-1));
            certGen.SetNotAfter(DateTime.UtcNow.AddYears(10));
            certGen.SetSerialNumber(BigInteger.ProbablePrime(120, random));
            certGen.SetPublicKey(keyPair.Public);

            certGen.AddExtension(
                X509Extensions.BasicConstraints,
                true,
                new BasicConstraints(false));

            certGen.AddExtension(
                X509Extensions.KeyUsage,
                true,
                new KeyUsage(KeyUsage.DigitalSignature | KeyUsage.KeyEncipherment));

            var sanNames = BuildSubjectAlternativeNames(hostnames);
            certGen.AddExtension(
                X509Extensions.SubjectAlternativeName,
                false,
                new GeneralNames(sanNames));

            ISignatureFactory signatureFactory = new Asn1SignatureFactory("SHA256WithRSA", keyPair.Private, random);
            Org.BouncyCastle.X509.X509Certificate bcCert = certGen.Generate(signatureFactory);

            var store = new Pkcs12StoreBuilder().Build();
            var certEntry = new X509CertificateEntry(bcCert);
            store.SetCertificateEntry(CertAlias, certEntry);
            store.SetKeyEntry(CertAlias, new AsymmetricKeyEntry(keyPair.Private), new[] { certEntry });

            using var ms = new MemoryStream();
            store.Save(ms, PfxPassword.ToCharArray(), random);
            return ms.ToArray();
        }

        private static GeneralName[] BuildSubjectAlternativeNames(IReadOnlyList<string> hostnames)
        {
            var names = new List<GeneralName>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void AddDns(string dns)
            {
                if (!seen.Add("dns:" + dns)) return;
                names.Add(new GeneralName(GeneralName.DnsName, dns));
            }

            void AddIp(string ip)
            {
                if (!seen.Add("ip:" + ip)) return;
                names.Add(new GeneralName(GeneralName.IPAddress, ip));
            }

            foreach (string host in hostnames)
            {
                if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
                {
                    AddDns("localhost");
                    AddIp("127.0.0.1");
                    continue;
                }
                if (IPAddress.TryParse(host, out IPAddress? ip))
                    AddIp(ip.ToString());
                else
                    AddDns(host);
            }

            if (names.Count == 0)
            {
                AddDns("localhost");
                AddIp("127.0.0.1");
            }

            return names.ToArray();
        }

        private static void SavePkcs12(byte[] pfxBytes, string hostsKey)
        {
            if (!Directory.Exists(CertDir))
                Directory.CreateDirectory(CertDir);
            File.WriteAllBytes(PfxPath, pfxBytes);
            string meta = "{\"hostnames\":\"" + TimelineJsonHelper.EscapeJsonString(hostsKey) + "\"}\n";
            File.WriteAllText(MetaPath, meta, Encoding.UTF8);
        }

        private static string? ReadMetaHosts(string meta)
        {
            int i = meta.IndexOf("\"hostnames\"", StringComparison.Ordinal);
            if (i < 0) return null;
            int q = meta.IndexOf('"', meta.IndexOf(':', i) + 1);
            if (q < 0) return null;
            int q2 = meta.IndexOf('"', q + 1);
            if (q2 < 0) return null;
            return meta.Substring(q + 1, q2 - q - 1);
        }
    }
}
