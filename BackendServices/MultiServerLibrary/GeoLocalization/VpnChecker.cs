using System;
using System.Net;
using System.Text.Json;
using MultiServerLibrary.Extension;
using MultiServerLibrary.HTTP;

namespace MultiServerLibrary.GeoLocalization
{
    public class VpnChecker
    {
        private readonly string ipQualityScoreKey;
        private readonly string vpnDetectionKey;

        public VpnChecker(string ipqsApiKey, string vpnDetectionApiKey = null)
        {
            ipQualityScoreKey = ipqsApiKey;
            vpnDetectionKey = vpnDetectionApiKey;
        }

        public bool IsVpnOrProxy(string ip)
        {
            const string fallbackHttpData = "{}";

            try
            {
                if (!InternetProtocolUtils.IsPrivate(IPAddress.Parse(ip)))
                {
                    using JsonDocument ipApiJson = JsonDocument.Parse(HTTPProcessor.RequestURLGET($"http://ip-api.com/json/{ip}?fields=as,isp,org,proxy,hosting") ?? fallbackHttpData);

                    bool hosting = ipApiJson.RootElement.GetProperty("hosting").GetBoolean();
                    bool proxy = ipApiJson.RootElement.GetProperty("proxy").GetBoolean();

                    if (hosting || proxy)
                    {
                        CustomLogger.LoggerAccessor.LogError($"[VpnChecker] - ip-api flagged {ip} (hosting={hosting}, proxy={proxy})");
                        return true;
                    }

                    if (!string.IsNullOrWhiteSpace(vpnDetectionKey))
                    {
                        using JsonDocument vpndJson = JsonDocument.Parse(HTTPProcessor.RequestURLGET($"https://api.vpndetection.io/{ip}?apikey={vpnDetectionKey}") ?? fallbackHttpData);

                        bool vpnd = IsFlagged(vpndJson, "is_vpn");
                        bool torNode = IsFlagged(vpndJson, "is_tor");
                        bool proxy3 = IsFlagged(vpndJson, "is_resproxy") || IsFlagged(vpndJson, "is_dcproxy") || IsFlagged(vpndJson, "is_pubproxy");

                        if (vpnd || torNode || proxy3)
                        {
                            CustomLogger.LoggerAccessor.LogError($"[VpnChecker] - VPNDetection flagged {ip} (VPN={vpnd}, Proxy={proxy3}, Tor={torNode})");
                            return true;
                        }
                    }

                    using JsonDocument ipqsJson = JsonDocument.Parse(HTTPProcessor.RequestURLGET($"https://ipqualityscore.com/api/json/ip/{ipQualityScoreKey}/{ip}") ?? fallbackHttpData);

                    bool vpn = ipqsJson.RootElement.GetProperty("vpn").GetBoolean();
                    bool proxy2 = ipqsJson.RootElement.GetProperty("proxy").GetBoolean();
                    bool tor = ipqsJson.RootElement.GetProperty("tor").GetBoolean();

                    if (vpn || proxy2 || tor)
                    {
                        CustomLogger.LoggerAccessor.LogError($"[VpnChecker] - IPQS flagged {ip} (VPN={vpn}, Proxy={proxy2}, Tor={tor})");
                        return true;
                    }
                }
#if DEBUG
                CustomLogger.LoggerAccessor.LogInfo($"[VpnChecker] - {ip} is OK.");
#endif
            }
            catch (Exception ex)
            {
                 CustomLogger.LoggerAccessor.LogError($"[VpnChecker] - an assertion was thrown while checking VPNs for ip:{ip}. (Exception:{ex})");
            }

            return false;
        }

        // A field the answer leaves out (a capped free key's answer has no is_vpn) reads as not flagged.
        private static bool IsFlagged(JsonDocument json, string field)
        {
            return json.RootElement.TryGetProperty(field, out JsonElement value) && value.ValueKind == JsonValueKind.True;
        }
    }
}
