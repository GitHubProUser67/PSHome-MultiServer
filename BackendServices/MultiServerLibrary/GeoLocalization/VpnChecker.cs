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
        private readonly string ip2LocationKey;

        public VpnChecker(string ipqsApiKey, string vpnDetectionApiKey = null, string ip2LocationApiKey = null)
        {
            ipQualityScoreKey = ipqsApiKey;
            vpnDetectionKey = vpnDetectionApiKey;
            ip2LocationKey = ip2LocationApiKey;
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

                    if (!string.IsNullOrWhiteSpace(ip2LocationKey))
                    {
                        using JsonDocument ip2lJson = JsonDocument.Parse(HTTPProcessor.RequestURLGET($"https://api.ip2location.io/?key={Uri.EscapeDataString(ip2LocationKey)}&ip={ip}") ?? fallbackHttpData);

                        // is_proxy is in every plan's answer; the proxy block (VPN, Tor, proxy type) only in the Security plan.
                        bool proxy4 = IsFlagged(ip2lJson, "is_proxy");
                        bool vpn2 = false, tor2 = false;
                        string proxyType = null;
                        if (ip2lJson.RootElement.TryGetProperty("proxy", out JsonElement proxyInfo) && proxyInfo.ValueKind == JsonValueKind.Object)
                        {
                            vpn2 = proxyInfo.TryGetProperty("is_vpn", out JsonElement vpnElement) && vpnElement.ValueKind == JsonValueKind.True;
                            tor2 = proxyInfo.TryGetProperty("is_tor", out JsonElement torElement) && torElement.ValueKind == JsonValueKind.True;
                            if (proxyInfo.TryGetProperty("proxy_type", out JsonElement proxyTypeElement) && proxyTypeElement.ValueKind == JsonValueKind.String)
                                proxyType = proxyTypeElement.GetString();
                        }

                        if (proxy4 || vpn2 || tor2)
                        {
                            CustomLogger.LoggerAccessor.LogError($"[VpnChecker] - IP2Location.io flagged {ip} (Proxy={proxy4}, VPN={vpn2}, Tor={tor2}, Type={proxyType ?? "-"})");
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
