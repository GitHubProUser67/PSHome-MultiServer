using DotNetty.Transport.Channels;
using Horizon.RT.Common;
using Horizon.RT.Models;
using Horizon.LIBRARY.Pipeline.Udp;
using System.Collections.Concurrent;
using System.Net;
using CustomLogger;
using Horizon.RT.Cryptography;
using MultiServerLibrary.Extension;
using Horizon.MUM.Models;

namespace Horizon.DME.Models
{
    public class DMEObject
    {
        protected static Random RNG = new();

        public IPAddress IP { get; protected set; } = IPAddress.Any;

        /// <summary>
        /// 
        /// </summary>
        public UdpServer? Udp { get; protected set; } = null;

        public ClientObject mumClient { get; protected set; }

        /// <summary>
        /// 
        /// </summary>
        public int UdpPort => Udp?.Port ?? -1;

        /// <summary>
        /// 
        /// </summary>
        public IChannel? Tcp { get; protected set; } = null;

        /// <summary>
        /// 
        /// </summary>
        public int DmeId { get; protected set; } = 0;

        /// <summary>
        /// 
        /// </summary>
        public World? DmeWorld { get; protected set; } = null;

        /// <summary>
        /// Current access token required to access the account.
        /// </summary>
        public string? Token { get; protected set; } = null;

        /// <summary>
        /// 
        /// </summary>
        public string? SessionKey { get; protected set; } = null;

        /// <summary>
        /// 
        /// </summary>
        public int ApplicationId { get; set; } = 0;

        /// <summary>
        /// 
        /// </summary>
        public int? MediusVersion { get; set; } = 0;

        /// <summary>
        /// 
        /// </summary>
        public uint ScertId { get; set; } = 0;

        /// <summary>
        /// 
        /// </summary>
        public RT_RECV_FLAG RecvFlag
        {
            get => _recvFlag;
            set => _recvFlag = value | (ForcedRecvFlags.TryGetValue(ApplicationId, out var forced) ? forced : 0);
        }

        private RT_RECV_FLAG _recvFlag = RT_RECV_FLAG.RECV_SINGLE | RT_RECV_FLAG.RECV_LIST;

        // Flags forced on per application id: WipEout 2048 (PS Vita, Medius 3.3 / protocol 113 client) never sends SET_RECV_FLAG yet expects lists and notifications.
        private static readonly Dictionary<int, RT_RECV_FLAG> ForcedRecvFlags = new()
        {
            { 23360, RT_RECV_FLAG.RECV_LIST | RT_RECV_FLAG.RECV_NOTIFICATION }
        };

        /// <summary>
        /// 
        /// </summary>
        public ConcurrentQueue<BaseScertMessage> TcpSendMessageQueue { get; } = new ConcurrentQueue<BaseScertMessage>();

        /// <summary>
        /// 
        /// </summary>
        public ConcurrentQueue<ScertDatagramPacket> UdpSendMessageQueue { get; } = new ConcurrentQueue<ScertDatagramPacket>();

        /// <summary>
        /// 
        /// </summary>
        public DateTime UtcLastServerEchoSent { get; set; } = DateTimeUtils.GetHighPrecisionUtcTime();

        /// <summary>
        /// 
        /// </summary>
        public DateTime UtcLastMessageReceived { get; protected set; } = DateTimeUtils.GetHighPrecisionUtcTime();

        /// <summary>
        /// RTT (ms)
        /// </summary>
        public uint LatencyMs { get; protected set; }

        /// <summary>
        /// 
        /// </summary>
        public DateTime TimeCreated { get; protected set; } = DateTimeUtils.GetHighPrecisionUtcTime();

        /// <summary>
        /// 
        /// </summary>
        public DateTime? TimeAuthenticated { get; protected set; } = null;

        /// <summary>
        /// 
        /// </summary>
        public bool Disconnected { get; protected set; } = false;

        /// <summary>
        /// 
        /// </summary>
        public IPEndPoint? RemoteUdpEndpoint { get; set; } = null;

        /// <summary>
        /// 
        /// </summary>
        public int AggTimeMs { get; set; } = 20;

        /// <summary>
        /// 
        /// </summary>
        long? LastAggTime { get; set; } = null;

        /// <summary>
        /// 
        /// </summary>
        public bool HasJoined { get; set; } = false;

        public virtual bool IsConnectingGracePeriod => !TimeAuthenticated.HasValue && (DateTimeUtils.GetHighPrecisionUtcTime() - TimeCreated).TotalSeconds < DmeClass.GetAppSettingsOrDefault(ApplicationId).ClientTimeoutSeconds;
        public virtual bool Timedout
        {
            get
            {
                if (IsConnectingGracePeriod)
                    _timedout = false;
                else
                {
                    const int expirationDelay = 2;
                    double deltaSec = (DateTimeUtils.GetHighPrecisionUtcTime() - UtcLastMessageReceived).TotalSeconds;
                    int timeoutThreshold = DmeClass.GetAppSettingsOrDefault(ApplicationId).ClientTimeoutSeconds;

                    if (deltaSec > timeoutThreshold + expirationDelay)
                    {
                        if (!_timedout)
                        {
                            _missedEchos++;
                            LoggerAccessor.LogWarn(
                                   $"[DMEObject] - TIMEOUT - Client {mumClient.AccountName} missed echo #{_missedEchos}. Delta={deltaSec:0.000}s, Threshold={timeoutThreshold}s"
                               );

                            if (_missedEchos > expirationDelay)
                            {
                                _missedEchos = 0;
                                _timedout = true;
                            }
                        }
                    }
                    else
                    {
                        if (_timedout)
                        {
                            _timedout = false;

                            LoggerAccessor.LogInfo(
                                $"[DMEObject] - RECOVERED - Client {mumClient.AccountName} recovered. Delta={deltaSec:0.000}s, Threshold={timeoutThreshold}s"
                            );
                        }

                        _missedEchos = 0;
                    }
                }

                return _timedout;
            }
        }
        public virtual bool LongTimedout
        {
            get
            {
                const int expirationDelay = 2;
                double deltaSec = (DateTimeUtils.GetHighPrecisionUtcTime() - UtcLastMessageReceived).TotalSeconds;
                int timeoutThreshold = DmeClass.GetAppSettingsOrDefault(ApplicationId).ClientLongTimeoutSeconds;

                if (deltaSec > timeoutThreshold + expirationDelay)
                {
                    if (!_long_timedout)
                    {
                        _missedLongEchos++;
                        LoggerAccessor.LogWarn(
                                 $"[DMEObject] - LONG_TIMEOUT - Client {mumClient.AccountName} missed echo #{_missedLongEchos}. Delta={deltaSec:0.000}s, Threshold={timeoutThreshold}s"
                             );

                        if (_missedLongEchos > expirationDelay)
                        {
                            _missedLongEchos = 0;
                            _long_timedout = true;
                        }
                    }
                }
                else
                {
                    if (_long_timedout)
                    {
                        _long_timedout = false;

                        LoggerAccessor.LogInfo(
                            $"[DMEObject] - LONG_RECOVERED - Client {mumClient.AccountName} recovered. Delta={deltaSec:0.000}s, Threshold={timeoutThreshold}s"
                        );
                    }

                    _missedLongEchos = 0;
                }

                return _long_timedout;
            }
        }
        public virtual bool IsConnected => !Disconnected && Tcp != null && Tcp.Active && mumClient.IsInGame && !LongTimedout;
        public virtual bool IsAuthenticated => TimeAuthenticated.HasValue;
        public virtual bool Destroy => Disconnected || (!IsConnected && !IsConnectingGracePeriod);
        public virtual bool IsDestroyed { get; protected set; } = false;
        public virtual bool IsAggTime => !LastAggTime.HasValue || (DateTimeUtils.GetMillisecondsSinceStartup() - LastAggTime.Value) >= AggTimeMs;

        /// <summary>
        /// 
        /// </summary>
        protected int _missedEchos;

        /// <summary>
        /// 
        /// </summary>
        protected int _missedLongEchos;

        /// <summary>
        /// 
        /// </summary>
        protected bool _timedout;

        /// <summary>
        /// 
        /// </summary>
        protected bool _long_timedout;

        public Action<DMEObject>? OnDestroyed;


        private DateTime _lastServerEchoValue = DateTime.UnixEpoch;
        private DateTime? _lastForceDisconnect = null;

        public DMEObject(string sessionKey, World dmeWorld, int dmeId, ClientObject mumClient)
        {
            SessionKey = sessionKey;

            DmeId = dmeId;
            DmeWorld = dmeWorld;
            AggTimeMs = DmeClass.GetAppSettingsOrDefault(ApplicationId).DefaultClientWorldAggTime;

            // Generate new token
            byte[] tokenBuf = new byte[12];
            RNG.NextBytes(tokenBuf);
            Token = Convert.ToBase64String(tokenBuf);

            this.mumClient = mumClient;

            UtcLastMessageReceived = UtcLastServerEchoSent = DateTimeUtils.GetHighPrecisionUtcTime();
        }

        public DMEObject(string sessionKey, ClientObject mumClient)
        {
            SessionKey = sessionKey;

            AggTimeMs = DmeClass.GetAppSettingsOrDefault(ApplicationId).DefaultClientWorldAggTime;

            // Generate new token
            byte[] tokenBuf = new byte[12];
            RNG.NextBytes(tokenBuf);
            Token = Convert.ToBase64String(tokenBuf);

            this.mumClient = mumClient;

            UtcLastMessageReceived = UtcLastServerEchoSent = DateTimeUtils.GetHighPrecisionUtcTime();
        }

        public void BeginUdp(CipherService? cipher)
        {
            if (Udp != null)
                return;

            Udp = new UdpServer(this, cipher);
            _ = Udp.Start();
        }

        public void QueueServerEcho()
        {
            TcpSendMessageQueue.Enqueue(new RT_MSG_SERVER_ECHO());
            UtcLastServerEchoSent = DateTimeUtils.GetHighPrecisionUtcTime();
        }

        public void OnRecvServerEcho(RT_MSG_SERVER_ECHO echo)
        {
            DateTime echoTime = echo.UnixTimestamp.ToUtcDateTime();
            double latencyMs = (DateTimeUtils.GetHighPrecisionUtcTime() - echoTime).TotalMilliseconds;

            if (latencyMs >= 0 && latencyMs < 10000)
                LatencyMs = (uint)latencyMs;

            _lastServerEchoValue = echoTime;
        }

        public void OnRecvClientEcho(RT_MSG_CLIENT_ECHO echo)
        {
            // older medius doesn't use server echo
            // so instead we'll increment our timeout dates by the client echo
            if (MediusVersion <= 108)
                // reply must be before sent for the timeout to work
                UtcLastServerEchoSent = DateTimeUtils.GetHighPrecisionUtcTime().AddSeconds(1);
        }

        public virtual void OnRecv(BaseScertMessage msg)
        {
            UtcLastMessageReceived = DateTimeUtils.GetHighPrecisionUtcTime();
        }

        public virtual void OnRecv(ScertDatagramPacket msg)
        {
            UtcLastMessageReceived = DateTimeUtils.GetHighPrecisionUtcTime();
        }

        public Task HandleIncomingMessages()
        {
            // udp
            if (Udp != null)
                return Udp.HandleIncomingMessages();

            return Task.CompletedTask;
        }

        public void HandleOutgoingMessages()
        {
            List<BaseScertMessage> responses = new List<BaseScertMessage>();

            // set aggtime to locked intervals of whatever is stored in AggTimeMs
            // sometimes this server will be +- a few milliseconds on an agg and
            // we don't want that to change when messages get sent
            //if (LastAggTime.HasValue)
            //    LastAggTime += AggTimeMs * ((Utils.GetMillisecondsSinceStartup() - LastAggTime.Value) / AggTimeMs);
            //else
            LastAggTime = DateTimeUtils.GetMillisecondsSinceStartup();

            // tcp
            if (Tcp != null)
            {
                while (TcpSendMessageQueue.TryDequeue(out var message))
                    responses.Add(message);

                // send
                if (responses.Count > 0)
                    _ = Tcp.WriteAndFlushAsync(responses);
            }

            // udp
            Udp?.HandleOutgoingMessages();
        }

        #region Connection / Disconnection

        public async Task Stop()
        {
            if (IsDestroyed)
                return;

            try
            {
                if (Udp != null)
                    await Udp.Stop();

                if (Tcp != null)
                {
                    await Tcp.CloseAsync();
                    Tcp = null;
                }
            }
            catch
            {

            }
            finally
            {
                OnDestroyed?.Invoke(this);
            }

            Tcp = null;
            Udp = null;
            IsDestroyed = true;
        }

        public void OnTcpConnected(IChannel channel)
        {
            Tcp = channel;
        }

        public void OnTcpDisconnected()
        {
            Disconnected = true;
        }

        public void OnUdpConnected()
        {

        }

        public void OnConnectionCompleted()
        {
            TimeAuthenticated = DateTimeUtils.GetHighPrecisionUtcTime();
        }

        public void ForceDisconnect()
        {
            DateTime now = DateTimeUtils.GetHighPrecisionUtcTime();
            if ((now - _lastForceDisconnect)?.TotalSeconds < 5)
                return;

            LoggerAccessor.LogWarn($"[DMEObject] - Force disconnecting client {this}");
            TcpSendMessageQueue.Enqueue(new RT_MSG_CLIENT_DISCONNECT_WITH_REASON() { Reason = 0 });
            _lastForceDisconnect = now;
        }

        #endregion

        #region Send Queue

        // Application messages that the clients of one platform of a title have no handler for, so the server does not relay them to those
        // clients. Per application id: the platform tag in the Medius account name that clients of that platform log in with, and the leading
        // payload bytes (class, id) of each message they lack.
        // WipEout 2048 (PS Vita) and WipEout HD Fury 2.51 (PS3) share app id 23360 for cross-play, and name their platform in the account
        // name ("<online id>+Vita", "<online id>+PS3"). 2048 broadcasts its "Netify" message (class 2, id 0x45) about once a second while in a
        // game. The id is one past the last message HD registers; HD's DME library answers an unknown id with an error (shown as
        // NetError 2500) and leaves the game.
        private static readonly Dictionary<int, (string AccountNameSuffix, byte[][] Prefixes)[]> UnhandledAppMessages = new()
        {
            { 23360, new[] { ("+PS3", new[] { new byte[] { 0x02, 0x45 } }) } }
        };

        private byte[][]? _unhandledPrefixes; // resolved on the first application message: an empty array when nothing is dropped
#if DEBUG
        private int _droppedAppMessages;
#endif

        private bool IsUnhandledAppMessage(BaseScertMessage message)
        {
            if (message is not RT_MSG_CLIENT_APP_SINGLE single || single.Payload == null)
                return false;

            if (_unhandledPrefixes == null)
            {
                if (!UnhandledAppMessages.TryGetValue(ApplicationId, out var platforms))
                    _unhandledPrefixes = Array.Empty<byte[]>();
                else
                {
                    string? accountName = mumClient?.AccountName;
                    if (accountName == null)
                        return false; // not logged in yet: decide on a later message
                    _unhandledPrefixes = platforms.Where(x => accountName.Contains(x.AccountNameSuffix, StringComparison.Ordinal))
                        .SelectMany(x => x.Prefixes).ToArray();
                }
            }

            foreach (byte[] prefix in _unhandledPrefixes)
            {
                // TODO: convert to the ReadOnlySpan<byte> EqualsTo overload once MultiServerLibrary has one.
                if (single.Payload.Length >= prefix.Length && single.Payload.AsSpan(0, prefix.Length).SequenceEqual(prefix))
                {
#if DEBUG
                    if (_droppedAppMessages++ == 0)
                        LoggerAccessor.LogInfo($"[DMEObject] - Not relaying application message {BitConverter.ToString(prefix)} to {mumClient?.AccountName} (DME id {DmeId}), which has no handler for it");
#endif
                    return true;
                }
            }

            return false;
        }

        public void EnqueueTcp(BaseScertMessage message)
        {
            if (IsUnhandledAppMessage(message))
                return;

            TcpSendMessageQueue.Enqueue(message);
        }

        public void EnqueueTcp(IEnumerable<BaseScertMessage> messages)
        {
            foreach (var message in messages)
                EnqueueTcp(message);
        }

        public void EnqueueTcp(IEnumerable<BaseMediusMessage> messages)
        {
            EnqueueTcp(messages.Select(x => new RT_MSG_SERVER_APP() { Message = x }));
        }

        public void EnqueueUdp(BaseScertMessage message)
        {
            if (IsUnhandledAppMessage(message))
                return;

            Udp?.Send(message);
        }

        public void EnqueueUdp(IEnumerable<BaseScertMessage> messages)
        {
            foreach (var message in messages)
                EnqueueUdp(message);
        }

        public void EnqueueUdp(BaseMediusMessage message)
        {
            EnqueueUdp(new RT_MSG_SERVER_APP() { Message = message });
        }

        public void EnqueueUdp(IEnumerable<BaseMediusMessage> messages)
        {
            EnqueueUdp(messages.Select(x => new RT_MSG_SERVER_APP() { Message = x }));
        }

        #endregion

        public bool HasRecvFlag(RT_RECV_FLAG flag)
        {
            if (MediusVersion <= 108)
                return true;

            return RecvFlag.HasFlag(flag);
        }

        #region SetIP
        public void SetIp(string ip)
        {
            if (string.IsNullOrEmpty(ip))
                return;

            switch (Uri.CheckHostName(ip))
            {
                case UriHostNameType.IPv4:
                    {
                        IP = IPAddress.Parse(ip);
                        break;
                    }
                case UriHostNameType.IPv6:
                    {
                        IP = IPAddress.Parse(ip).MapToIPv4();
                        break;
                    }
                case UriHostNameType.Dns:
                    {
                        IP = Dns.GetHostAddresses(ip).FirstOrDefault()?.MapToIPv4() ?? IPAddress.Any;
                        break;
                    }
                default:
                    {
                        LoggerAccessor.LogError($"Unhandled UriHostNameType {Uri.CheckHostName(ip)} from {ip} in DMEObject.SetIp()");
                        break;
                    }
            }
        }
        #endregion

        public override string ToString()
        {
            return $"(worldId: {DmeWorld?.WorldId}, clientId: {DmeId})";
        }
    }
}