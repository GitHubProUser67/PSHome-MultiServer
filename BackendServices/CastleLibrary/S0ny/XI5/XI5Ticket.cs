using CastleLibrary.S0ny.XI5.PSNVerification;
using CastleLibrary.S0ny.XI5.Types;
using CastleLibrary.Utils;
using CustomLogger;
using EndianTools;
using Org.BouncyCastle.Asn1;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.Math;
using Org.BouncyCastle.OpenSsl;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace CastleLibrary.S0ny.XI5
{
    // https://www.psdevwiki.com/ps3/X-I-5-Ticket
    // https://github.com/RipleyTom/rpcn/blob/master/src/server/client/ticket.rs
    public class XI5Ticket
    {
        public const string RPCNSigner = "RPCN";

        // ticket version (2 bytes), header (4 bytes), ticket length (2 bytes) = 8 bytes
        private const byte headerLength = 8;
        // ticket version (2 bytes), header (4 bytes), ticket length (4 bytes) = 10 bytes
        private const byte headerLengthVer40 = 10;
        // 4.0 body item header: tag (2 bytes), length (4 bytes) = 6 bytes
        private const byte bodyHeaderLengthVer40 = 6;

        private static readonly ECDsaSigner ECDsaRPCN = CreateRPCNVerifier();

        private const string DefaultRPCNPublicKeyPem = "-----BEGIN PUBLIC KEY-----\r\n" +
            "ME4wEAYHKoZIzj0CAQYFK4EEACADOgAEsHvA8K3bl2V+nziQOejSucl9wqMdMELn\r\n" +
            "0Eebk9gcQrCr32xCGRox4x+TNC+PAzvVKcLFf9taCn0=\r\n" +
            "-----END PUBLIC KEY-----";

        // The RPCN ticket public key can be overridden with a PEM file (a private RPCN signs with its own key) through the
        // environment variable RPCN_TICKET_PUBLIC_KEY_FILE. Any failure to load it falls back to upstream RPCN's key.
        private static ECDsaSigner CreateRPCNVerifier()
        {
            string pubKeyFile = Environment.GetEnvironmentVariable("RPCN_TICKET_PUBLIC_KEY_FILE");
            if (!string.IsNullOrEmpty(pubKeyFile))
            {
                try
                {
                    ECDsaSigner custom = InitVerifier(File.ReadAllText(pubKeyFile));
                    LoggerAccessor.LogInfo($"[XI5Ticket] - Custom RPCN ticket public key loaded from {pubKeyFile}");
                    return custom;
                }
                catch (Exception ex)
                {
                    LoggerAccessor.LogError($"[XI5Ticket] - Failed to load the RPCN ticket public key from {pubKeyFile}, using the default key: {ex.Message}");
                }
            }

            return InitVerifier(DefaultRPCNPublicKeyPem);
        }

        private static ECDsaSigner InitVerifier(string pem)
        {
            ECDsaSigner signer = new ECDsaSigner();
            using (PemReader pr = new PemReader(new StringReader(pem)))
                signer.Init(false, (ECPublicKeyParameters)pr.ReadObject());
            return signer;
        }

        public TicketVersion TicketVersion { get; private set; }
        public string SerialId { get; set; }
        public uint IssuerId { get; set; }

        public DateTime IssuedDate { get; set; }
        public DateTime ExpiryDate { get; set; }

        public ulong UserId { get; set; }
        public string Username { get; set; }

        public string Country { get; set; }
        public string Domain { get; set; }

        public string ServiceId { get; set; }
        public string TitleId { get; set; }

        public uint StatusHeader { get; set; }
        /// <summary>4.0: the age byte (top byte of the status value). 2.0/2.1/3.0: the u16 as stored.</summary>
        public ushort Age { get; set; }
        /// <summary>4.0: the low 16 bits of the status value. 2.0/2.1/3.0: the u16 as stored.</summary>
        public ushort Status { get; set; }
        /// <summary>4.0 only: the full status value (age in the top byte, status flags below).</summary>
        public uint StatusValue { get; set; }
        /// <summary>The status duration. The 4.0 item is a u64; it is truncated to this uint.</summary>
        public uint StatusDuration { get; set; }
        public uint Dob { get; set; }
        /// <summary>4.0: the bytes inside the 0x3000 item after the parsed items (empty for tickets RPCN issues).</summary>
        public byte[] ExtraDataVer40 { get; set; }
        /// <summary>4.0 only: the entitlement list (0x3010) data, not parsed.</summary>
        public byte[] Entitlements { get; set; }
        /// <summary>4.0 only: the cookie item (0x3012) data inside the body, null when absent.</summary>
        public byte[] Cookie { get; set; }
        public uint TicketLength { get; set; }

        public string SignatureIdentifier { get; set; }
        public byte[] SignatureData { get; protected set; }
        public byte[] HashedMessage { get; set; } = Array.Empty<byte>();
        public byte[] Message { get; set; } = Array.Empty<byte>();
        public string HashName { get; set; } = string.Empty;
        public string CurveName { get; set; } = string.Empty;
        public BigInteger R { get; set; } = BigInteger.Zero;
        public BigInteger S { get; set; } = BigInteger.Zero;
        public bool Valid { get; protected set; } = false;
        public bool IsSignedByRPCN
        {
            get
            {
                return RPCNSigner.Equals(SignatureIdentifier, StringComparison.OrdinalIgnoreCase);
            }
        }

        private byte[] _fullBodyData;
        private byte[] _footer;
#if NET7_0_OR_GREATER
        internal static readonly Regex ServiceIdRegex = GeneratedRegex();
#else
        internal static readonly Regex ServiceIdRegex = new Regex("(?<=-)[A-Z0-9]{9}(?=_)", RegexOptions.Compiled);
#endif
        public static XI5Ticket ReadFromBytes(byte[] ticketData, PayloadVersionsEnum enabled = PayloadVersionsEnum.V20 | PayloadVersionsEnum.V21 | PayloadVersionsEnum.V30, string serviceIdCriteria = null)
        {
            using (MemoryStream ms = new MemoryStream(ticketData))
                return ReadFromStream(ms, enabled, serviceIdCriteria);
        }

        public static XI5Ticket ReadFromStream(Stream ticketStream, PayloadVersionsEnum enabled = PayloadVersionsEnum.V20 | PayloadVersionsEnum.V21 | PayloadVersionsEnum.V30, string serviceIdCriteria = null)
        {
            bool rpcn = false;
            byte[] ticketData;
            if (ticketStream is MemoryStream ms && ms.TryGetBuffer(out ArraySegment<byte> buffer))
                ticketData = buffer.Array.Take((int)ms.Length).ToArray();
            else
            {
                using (MemoryStream tempMs = new MemoryStream())
                {
                    ticketStream.CopyTo(tempMs);
                    ticketData = tempMs.ToArray();
                }

                // reset stream position
                ticketStream.Position = 0;
            }

            TicketVersion version = new TicketVersion(ticketStream.ReadUShort());
            bool isVer40 = version.Major == 4 && version.Minor == 0;
            uint size = ticketStream.ReadTicketHeader(isVer40);
            long bodyStart = ticketStream.Position;
            long actualLength = ticketStream.Length - (isVer40 ? headerLengthVer40 : headerLength);

            XI5Ticket ticket = new XI5Ticket()
            {
                _fullBodyData = isVer40 ? ReadFullBodyVer40(ticketStream) : ReadFullBody(ticketStream),
            };

            // Ver40 tickets has a non-conventional structure which can offset the footer a bit, only read it after having parsed the full ticket.
            if (!isVer40)
                ticket._footer = ReadFooter(ticketStream);

            ticket.TicketVersion = version;

            // Determine payload version enum from the ticket version
            static bool TryGetPayloadVersion(TicketVersion ver, out PayloadVersionsEnum payloadVersion)
            {
                payloadVersion = ver switch
                {
                    { Major: 2, Minor: 0 } => PayloadVersionsEnum.V20,
                    { Major: 2, Minor: 1 } => PayloadVersionsEnum.V21,
                    { Major: 3, Minor: 0 } => PayloadVersionsEnum.V30,
                    { Major: 4, Minor: 0 } => PayloadVersionsEnum.V40,
                    _ => default
                };

                return payloadVersion != default;
            }

            // Try resolve version
            if (!TryGetPayloadVersion(ticket.TicketVersion, out PayloadVersionsEnum verEnum))
                throw new FormatException($"[XI5Ticket] - Unknown/unhandled ticket version {ticket.TicketVersion}.");

            // Assert version is enabled
            if (!CheckVersion(enabled, verEnum))
                throw new UnauthorizedAccessException($"[XI5Ticket] - ticket version {ticket.TicketVersion} while being banned.");

            if (size > actualLength)
                throw new FormatException($"[XI5Ticket] - Expected ticket length to be at least {size} bytes, but was {actualLength} bytes.");
            else if (size < actualLength)
            {
                byte[] trimmedTicket = new byte[size + (isVer40 ? headerLengthVer40 : headerLength)];
                Array.Copy(ticketData, 0, trimmedTicket, 0, trimmedTicket.Length);
                return ReadFromBytes(trimmedTicket);
            }

            // skip existing dt and size (4.0: tag + u32 length)
            ticketStream.Seek(bodyStart + (verEnum == PayloadVersionsEnum.V40 ? bodyHeaderLengthVer40 : 4), SeekOrigin.Begin);

            switch (verEnum)
            {
                case PayloadVersionsEnum.V20:
                    ticket.ParseTicketV2_0(ticketStream);
                    break;
                case PayloadVersionsEnum.V21:
                    ticket.ParseTicketV2_1(ticketStream);
                    break;
                case PayloadVersionsEnum.V30:
                    ticket.ParseTicketV3_0(ticketStream);
                    break;
                case PayloadVersionsEnum.V40:
                    ticket.ParseTicketV4_0(ticketStream);
                    ticket._footer = ReadFooter(ticketStream);
                    if (ticketStream.Position != ticketStream.Length)
                        throw new FormatException("[XI5Ticket] - Unexpected data after the footer");
                    break;
            }

            using (MemoryStream footerStream = new MemoryStream(ticket._footer))
            {
                ticket.SignatureIdentifier = ReadBinaryAsString(footerStream);
                ticket.SignatureData = ReadBinary(footerStream);
            }

            rpcn = ticket.IsSignedByRPCN;

            DerSequence seq;
            DateTime currentTime = DateTime.UtcNow;
            bool isValidTimestamp = ticket.IssuedDate <= currentTime && ticket.ExpiryDate >= currentTime;
            bool isValidServiceId = string.IsNullOrEmpty(serviceIdCriteria) || ticket.ServiceId.Contains(serviceIdCriteria);

            if (rpcn)
            {
                seq = new Asn1InputStream(ParseSignature(ticket.SignatureData)).ReadObject() as DerSequence;

                if (seq != null)
                {
#if NET6_0_OR_GREATER
                    ticket.Message = ticketData.AsSpan().Slice((int)bodyStart, ticket._fullBodyData.Length).ToArray();
#else
                        ticket.Message = new byte[ticket._fullBodyData.Length];
                        Array.Copy(ticketData, (int)bodyStart, ticket.Message, 0, ticket._fullBodyData.Length);
#endif
                    ticket.HashedMessage = NetHasher.DotNetHasher.ComputeSHA224(ticket.Message);
                    ticket.HashName = "SHA224";
                    ticket.CurveName = "secp224k1";

                    ticket.Valid = isValidTimestamp && isValidServiceId && ECDsaRPCN.VerifySignature(ticket.HashedMessage, ((DerInteger)seq[0]).Value, ((DerInteger)seq[1]).Value);
                }
            }
            else if (isVer40) // TODO, figuring out the 4.0 hash algorithm.
            {
#if DISABLE_PSN_XI5_VERIFICATION
                // PSN verification is disabled, as for the other versions: accept on the timestamp and service id.
                ticket.Valid = isValidTimestamp && isValidServiceId;
#else
                // The PSN 4.0 signature scheme is unknown, so a 4.0 ticket not signed by RPCN cannot be verified: refuse it.
                LoggerAccessor.LogWarn($"[XI5Ticket] - Refusing a 4.0 ticket signed by {ticket.SignatureIdentifier}: only RPCN 4.0 signatures can be verified.");
                ticket.Valid = false;
#endif
            }
            else
            {
                List<ITicketPublicSigningKey> psnSigningKeys = null;

                seq = new Asn1InputStream(ParseSignature(ticket.SignatureData)).ReadObject() as DerSequence;

                if (seq != null)
                {
#if NET6_0_OR_GREATER
                    ticket.Message = ticketData.AsSpan()[..ticketData.AsSpan().IndexOf(ticket.SignatureData)].ToArray();
#else
                            int index = IndexOfSequence(ticketData, ticket.SignatureData);
                            if (index >= 0)
                            {
                                byte[] message = new byte[index];
                                Array.Copy(ticketData, 0, message, 0, index);
                                ticket.Message = message;
                            }
#endif
                    ticket.HashedMessage = NetHasher.DotNetHasher.ComputeSHA1(ticket.Message);
                    ticket.HashName = "SHA1";
                    ticket.CurveName = "secp192r1";

                    psnSigningKeys = SigningKeyResolver.GetSigningKeys(ticket.SignatureIdentifier, ticket.TitleId);

                    // verify ticket signature or skip them depending the compiler options and/or the current ticket version
                    ticket.Valid = isValidTimestamp && isValidServiceId && (psnSigningKeys == null || psnSigningKeys.Any(key =>
                           SigningKeyResolver.VerifyTicketSignature(ticket.HashedMessage, key.PemStr, seq)));
                }
            }

            if (!isValidTimestamp)
            {
                LoggerAccessor.LogError($"[XI5Ticket] - Timestamp of the ticket data was invalid, likely an exploit. (IssuedDate:{ticket.IssuedDate} ExpiryDate:{ticket.ExpiryDate} CurrentTime:{currentTime})");
                return ticket;
            }
            else if (!isValidServiceId)
            {
                LoggerAccessor.LogError($"[XI5Ticket] - ServiceId of the ticket data was invalid, likely an exploit. (ServiceId:{ticket.ServiceId} ExpectedCriteria:{serviceIdCriteria})");
                return ticket;
            }
#if DEBUG
            if (!ticket.Valid)
            {
                LoggerAccessor.LogWarn($"[XI5Ticket] - Invalid ticket data sent at:{DateTime.Now} with TitleId:{ticket.TitleId} with payload:{{{ticketData.BytesToHexStr()}}}");

                var curveCache = new Dictionary<string, ECDomainParameters>();
                var validPoints = new List<Org.BouncyCastle.Math.EC.ECPoint>();

                ECDomainParameters curve = curveCache.ContainsKey(ticket.CurveName) ? curveCache[ticket.CurveName] : EcdsaFinder.CurveFromName(ticket.CurveName);
                if (!curveCache.ContainsKey(ticket.CurveName))
                    curveCache.Add(ticket.CurveName, curve);

                byte[] sigBackup = ticket.SignatureData;
                Asn1Sequence sig = ParseSignature(ticket);

                if (sig == null || sig.Count != 2)
                {
                    LoggerAccessor.LogWarn($"[XI5Ticket] - Ticket for {ticket.TitleId} has invalid signature (nsig: {{{ticket.SignatureData.BytesToHexStr()}}} - orig sig: {{{sigBackup.BytesToHexStr()}}})");
                    return ticket;
                }

                ticket.R = ((DerInteger)sig[0]).PositiveValue;
                ticket.S = ((DerInteger)sig[1]).PositiveValue;

                validPoints.AddRange(EcdsaFinder.RecoverPublicKey(curve, ticket));

                LoggerAccessor.LogWarn($"[XI5Ticket] - Valid points: {validPoints.Count}");

                var alreadyChecked = new List<Org.BouncyCastle.Math.EC.ECPoint>();
                foreach (Org.BouncyCastle.Math.EC.ECPoint p in validPoints)
                {
                    if (alreadyChecked.Contains(p)) continue;
                    Org.BouncyCastle.Math.EC.ECPoint normalized = p.Normalize();
                    int count = validPoints.Count(x =>
                        x.Normalize().AffineXCoord.Equals(normalized.AffineXCoord) &&
                        x.Normalize().AffineYCoord.Equals(normalized.AffineYCoord));
                    if (count <= 1 && validPoints.Count > 2) continue;

                    LoggerAccessor.LogWarn("[XI5Ticket] - =====");
                    LoggerAccessor.LogWarn($"[XI5Ticket] - {normalized.AffineXCoord}");
                    LoggerAccessor.LogWarn($"[XI5Ticket] - {normalized.AffineYCoord}");
                    LoggerAccessor.LogWarn($"[XI5Ticket] - n={count}");
                    LoggerAccessor.LogWarn("[XI5Ticket] - =====");
                    alreadyChecked.Add(p);
                }

                if (alreadyChecked.Count == 0)
                    LoggerAccessor.LogWarn("[XI5Ticket] - all points are unique :(");
            }
#endif
            return ticket;
        }

        private void ParseTicketV2_0(Stream bodyStream)
        {
            SerialId = ReadBinaryAsString(bodyStream);
            IssuerId = ReadUInt(bodyStream);
            IssuedDate = ReadTime(bodyStream);
            ExpiryDate = ReadTime(bodyStream);
            UserId = ReadULong(bodyStream);
            Username = ReadString(bodyStream);
            Country = ReadBinaryAsString(bodyStream);
            Domain = ReadString(bodyStream);
            ServiceId = ReadBinaryAsString(bodyStream);
            TitleId = ServiceIdRegex.Matches(ServiceId)[0].ToString();

            StatusHeader = bodyStream.ReadUInt();

            Age = bodyStream.ReadUShort();
            Status = bodyStream.ReadUShort();

            //TODO ???
            //unknown
            ReadEmptyData(bodyStream, 2);
        }

        private void ParseTicketV2_1(Stream bodyStream)
        {
            SerialId = ReadBinaryAsString(bodyStream);
            IssuerId = ReadUInt(bodyStream);
            IssuedDate = ReadTime(bodyStream);
            ExpiryDate = ReadTime(bodyStream);
            UserId = ReadULong(bodyStream);
            Username = ReadString(bodyStream);
            Country = ReadBinaryAsString(bodyStream);
            Domain = ReadString(bodyStream);
            ServiceId = ReadBinaryAsString(bodyStream);
            TitleId = ServiceIdRegex.Matches(ServiceId)[0].ToString();

            StatusHeader = bodyStream.ReadUInt();

            Age = bodyStream.ReadUShort();
            Status = bodyStream.ReadUShort();

            StatusDuration = bodyStream.ReadUInt();
            Dob = bodyStream.ReadUInt();
        }

        private void ParseTicketV3_0(Stream bodyStream)
        {
            SerialId = ReadBinaryAsString(bodyStream);
            IssuerId = ReadUInt(bodyStream);
            IssuedDate = ReadTime(bodyStream);
            ExpiryDate = ReadTime(bodyStream);
            UserId = ReadULong(bodyStream);
            Username = ReadString(bodyStream);
            Country = ReadBinaryAsString(bodyStream);
            Domain = ReadString(bodyStream);
            ServiceId = ReadBinaryAsString(bodyStream);
            TitleId = ServiceIdRegex.Matches(ServiceId)[0].ToString();

            var header = ReadTicketSectionHeader(bodyStream);
            if (header.Item1 != Sectiontype.DateOfBirth)
                throw new FormatException($"[XI5Ticket] - Expected section to be {nameof(Sectiontype.DateOfBirth)}, " +
                        $"was really {header.Item1} ({(int)header.Item1})");

            Dob = bodyStream.ReadUInt();

            StatusHeader = bodyStream.ReadUInt();

            Age = bodyStream.ReadUShort();
            Status = bodyStream.ReadUShort();

            header = ReadTicketSectionHeader(bodyStream);
            if (header.Item1 != Sectiontype.EntitlementList)
                throw new FormatException($"[XI5Ticket] - Expected section to be {nameof(Sectiontype.EntitlementList)}, " +
                                              $"was really {header.Item1} ({(int)header.Item1})");

            ReadEmptyData(bodyStream);
        }

        // Version 4.0 body: the 0x3000 item has a 6-byte header (tag, u32 length), as the PS Vita system library reads it.
        // Returns the whole item, header included.
        private static byte[] ReadFullBodyVer40(Stream stream)
        {
            long start = stream.Position;
            ushort dt = stream.ReadUShort();
            if (dt != (ushort)Datatype.Body)
                throw new InvalidDataException($"[XI5Ticket] - Expected datatype: {Datatype.Body} | Actual datatype: {(Datatype)dt}");

            long total = bodyHeaderLengthVer40 + (long)stream.ReadUInt();
            if (start + total > stream.Length)
                throw new FormatException($"[XI5Ticket] - Body of {total} bytes does not fit the ticket");

            byte[] data = new byte[total];
            stream.Seek(start, SeekOrigin.Begin);
            if (!stream.ReadAll(data, 0, data.Length))
                throw new EndOfStreamException($"[XI5Ticket] - Failed to read {total} bytes from stream");
            return data;
        }

        private void ParseTicketV4_0(Stream bodyStream)
        {
            SerialId = ReadBinaryAsString(bodyStream);
            IssuerId = ReadUInt(bodyStream);
            IssuedDate = ReadTime(bodyStream);
            ExpiryDate = ReadTime(bodyStream);
            UserId = ReadULong(bodyStream);
            Username = ReadString(bodyStream);
            Country = ReadBinaryAsString(bodyStream);
            Domain = ReadString(bodyStream);
            ServiceId = ReadBinaryAsString(bodyStream);
            TitleId = ServiceIdRegex.Matches(ServiceId)[0].ToString();

            var header = ReadTicketSectionHeader(bodyStream);
            if (header.Item1 != Sectiontype.DateOfBirth)
                throw new FormatException($"[XI5Ticket] - Expected section to be {nameof(Sectiontype.DateOfBirth)}, " +
                        $"was really {header.Item1} ({(int)header.Item1})");

            Dob = bodyStream.ReadUInt();

            // End of the 0x3000 item (the footer follows it).
            long bodyEnd = headerLengthVer40 + _fullBodyData.Length;

            StatusHeader = bodyStream.ReadUInt();

            // The status is a type-1 item (StatusHeader is its tag and length): age in the top byte, flags below.
            StatusValue = bodyStream.ReadUInt();
            Age = (ushort)(StatusValue >> 24);
            Status = (ushort)(StatusValue & 0xFFFF);

            // Optional status duration (type 7, u64).
            if (PeekUShort(bodyStream) == (ushort)Datatype.Time)
            {
                bodyStream.ReadUShort();
                ushort durationSize = bodyStream.ReadUShort();
                if (durationSize != 8)
                    throw new FormatException($"[XI5Ticket] - Unexpected status duration size {durationSize}");
                StatusDuration = (uint)bodyStream.ReadULong();
            }

            // Entitlement list: u16 tag, u32 length, packed entries (kept unparsed).
            ushort listTag = bodyStream.ReadUShort();
            if (listTag != (ushort)Datatype.EntitlementList)
                throw new FormatException($"[XI5Ticket] - Expected section to be {nameof(Datatype.EntitlementList)}, " +
                                              $"was really {listTag:X4}");
            uint listSize = bodyStream.ReadUInt();
            if (bodyStream.Position + listSize > bodyEnd)
                throw new FormatException($"[XI5Ticket] - Entitlement list of {listSize} bytes does not fit the body");
            Entitlements = new byte[listSize];
            if (!bodyStream.ReadAll(Entitlements, 0, Entitlements.Length))
                throw new EndOfStreamException($"[XI5Ticket] - Failed to read {listSize} bytes from stream");

            // Optional cookie (0x3012, u16 length) after the list, inside the body.
            if (bodyStream.Position + 4 <= bodyEnd && PeekUShort(bodyStream) == (ushort)Datatype.Cookie)
            {
                bodyStream.ReadUShort();
                ushort cookieSize = bodyStream.ReadUShort();
                if (bodyStream.Position + cookieSize > bodyEnd)
                    throw new FormatException($"[XI5Ticket] - Cookie of {cookieSize} bytes does not fit the body");
                Cookie = new byte[cookieSize];
                if (!bodyStream.ReadAll(Cookie, 0, Cookie.Length))
                    throw new EndOfStreamException($"[XI5Ticket] - Failed to read {cookieSize} bytes from stream");
            }

            // Whatever the parser did not consume inside the 0x3000 item (unknown items).
            if (bodyStream.Position > bodyEnd)
                throw new FormatException($"[XI5Ticket] - Body items run {bodyStream.Position - bodyEnd} bytes past the end of the body");
            ExtraDataVer40 = new byte[bodyEnd - bodyStream.Position];
            if (!bodyStream.ReadAll(ExtraDataVer40, 0, ExtraDataVer40.Length))
                throw new EndOfStreamException($"[XI5Ticket] - Failed to read {ExtraDataVer40.Length} bytes from stream");

            // The footer item (0x3002) follows the 0x3000 item and ends the ticket.
            if (bodyEnd + 4 > bodyStream.Length || PeekUShort(bodyStream) != (ushort)Datatype.Footer)
                throw new FormatException($"[XI5Ticket] - Expected the footer item ({(ushort)Datatype.Footer:X4}) after the body");
        }

        private static ushort PeekUShort(Stream stream)
        {
            long position = stream.Position;
            ushort value = stream.ReadUShort();
            stream.Seek(position, SeekOrigin.Begin);
            return value;
        }

        private static byte[] ReadFullField(Stream stream, Datatype expected)
        {
            Datatype dt = (Datatype)stream.ReadUShort();
            if (dt != expected && dt != Datatype.Empty)
                throw new InvalidDataException($"[XI5Ticket] - Expected datatype: {expected} | Actual datatype: {dt}");

            ushort size = stream.ReadUShort();
            byte[] data = new byte[size+4]; //with datatype and size included
            stream.Seek(-4, SeekOrigin.Current);
            if (!stream.ReadAll(data, 0, data.Length))
                throw new EndOfStreamException($"[XI5Ticket] - Failed to read {size} bytes from stream");
            return data;
        }

        private static byte[] ReadField(Stream stream, Datatype expected)
        {
            Datatype dt = (Datatype)stream.ReadUShort();
            if (dt != expected && dt != Datatype.Empty)
                throw new InvalidDataException($"[XI5Ticket] - Expected datatype: {expected} | Actual datatype: {dt}");

            ushort size = stream.ReadUShort();
            byte[] data = new byte[size];
            if (!stream.ReadAll(data, 0, size))
                throw new EndOfStreamException($"[XI5Ticket] - Failed to read {size} bytes from stream");
            return data;
        }

        private static void ReadEmptyData(Stream stream, int sections = 1)
        {
            for (int i = 0; i < sections; i++)
                ReadField(stream, Datatype.Empty);
        }

        private static byte[] ReadBody(Stream stream) => ReadField(stream, Datatype.Body);
        private static byte[] ReadFullBody(Stream stream) => ReadFullField(stream, Datatype.Body);
        private static byte[] ReadFooter(Stream stream) => ReadField(stream, Datatype.Footer);
        private static byte[] ReadFullFooter(Stream stream) => ReadFullField(stream, Datatype.Footer);
        private static byte[] ReadBinary(Stream stream) => ReadField(stream, Datatype.Binary);
        private static byte[] ReadFullBinary(Stream stream) => ReadFullField(stream, Datatype.Binary);

        private static string ReadBinaryAsString(Stream stream)
        {
            byte[] data = ReadBinary(stream);
            int inx = Array.FindIndex(data, 0, (x) => x == 0); //search for 0
            if (inx >= 0)
                return Encoding.UTF8.GetString(data, 0, inx);
            return Encoding.UTF8.GetString(data);
        }

        private static ushort ReadUShort(Stream stream)
        {
            return EndianAwareConverter.ToUInt16(ReadField(stream, Datatype.Binary), Endianness.BigEndian, 0);
        }

        private static uint ReadUInt(Stream stream)
        {
            return EndianAwareConverter.ToUInt32(ReadField(stream, Datatype.UInt), Endianness.BigEndian, 0);
        }

        private static DateTime ReadTime(Stream stream)
        {
            byte[] data = ReadField(stream, Datatype.Time);
            if (BitConverter.IsLittleEndian)
                Array.Reverse(data);
            return DateTimeOffset.FromUnixTimeMilliseconds((long)BitConverter.ToUInt64(data, 0)).UtcDateTime;
        }

        private static ulong ReadULong(Stream stream)
        {
            return EndianAwareConverter.ToUInt64(ReadField(stream, Datatype.ULong), Endianness.BigEndian, 0);
        }

        private static string ReadString(Stream stream)
        {
            byte[] data = ReadField(stream, Datatype.String);
            int inx = Array.FindIndex(data, 0, (x) => x == 0); //search for 0
            if (inx >= 0)
                return Encoding.UTF8.GetString(data, 0, inx);
            return Encoding.UTF8.GetString(data);
        }

        private static (Sectiontype, ushort, long) ReadTicketSectionHeader(Stream stream)
        {
            long position = stream.Position;

            byte sectionHeader = (byte)stream.ReadByte();
            if (sectionHeader != 0x30)
                throw new FormatException($"[XI5Ticket] - Expected 0x30 for section header, was {sectionHeader}. Offset is {position + 1}");

            Sectiontype type = (Sectiontype)stream.ReadByte();
            ushort length = stream.ReadUShort();

            return (type, length, position);
        }

        private static (Sectiontype, long) PeekReadTicketSectionHeaderProperties(Stream stream)
        {
            long position = stream.Position;

            byte sectionHeader = (byte)stream.ReadByte();
            if (sectionHeader != 0x30)
                throw new FormatException($"[XI5Ticket] - Expected 0x30 for section header, was {sectionHeader}. Offset is {position + 1}");

            Sectiontype type = (Sectiontype)stream.ReadByte();

            return (type, position);
        }

        private static bool CheckVersion(PayloadVersionsEnum enabled, PayloadVersionsEnum version)
        {
            return (enabled & version) == version;
        }

        /// <summary>
        /// Attempts to repair DER-encoded ECDSA signatures that may contain
        /// up to two trailing non-DER bytes (observed in PlayStation signatures).
        /// </summary>
        public static byte[] ParseSignature(byte[] sig)
        {
            int sigSize = sig.Length;

            byte[] current = new byte[sigSize];
            Array.Copy(sig, 0, current, 0, sigSize);

            // Up to two attempts because PSN may append 1–2 stray bytes
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    // If parsing succeeds, return this version
                    Asn1Object.FromByteArray(current);
                    return current;
                }
                catch
                {
#if NETCOREAPP3_0_OR_GREATER || NETSTANDARD2_1_OR_GREATER
                    current = current.SkipLast(1).ToArray();
#else
                    if (current.Length > 0)
                        current = current.Take(current.Length - 1).ToArray();
#endif
                }
            }
            // Parsing never succeeded
            throw new InvalidOperationException("[XI5Ticket] - Invalid or unrecoverable DER signature.");
        }

        /// <summary>
        /// Attempts to repair DER-encoded ECDSA signatures that may contain
        /// up to two trailing non-DER bytes (observed in PlayStation signatures).
        /// </summary>
        public static Asn1Sequence ParseSignature(XI5Ticket ticket)
        {
            int sigSize = ticket.SignatureData.Length;

            byte[] current = new byte[sigSize];
            Array.Copy(ticket.SignatureData, 0, current, 0, sigSize);

            // Up to two attempts because PSN may append 1–2 stray bytes
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    // If parsing succeeds, return this version
                    Asn1Object.FromByteArray(current);
                    return (Asn1Sequence)Asn1Object.FromByteArray(current);
                }
                catch
                {
#if NETCOREAPP3_0_OR_GREATER || NETSTANDARD2_1_OR_GREATER
                    current = current.SkipLast(1).ToArray();
#else
                    if (current.Length > 0)
                        current = current.Take(current.Length - 1).ToArray();
#endif
                }
            }
            // Parsing never succeeded
            throw new InvalidOperationException("[XI5Ticket] - Invalid or unrecoverable DER signature.");
        }

#if !NET6_0_OR_GREATER
        private static int IndexOfSequence(byte[] array, byte[] sequence)
        {
            if (sequence.Length == 0)
                return -1;

            for (int i = 0; i <= array.Length - sequence.Length; i++)
            {
                bool found = true;
                for (int j = 0; j < sequence.Length; j++)
                {
                    if (array[i + j] != sequence[j])
                    {
                        found = false;
                        break;
                    }
                }
                if (found)
                    return i;
            }
            return -1;
        }
#endif
#if NET7_0_OR_GREATER

        [GeneratedRegex("(?<=-)[A-Z0-9]{9}(?=_)", RegexOptions.Compiled)]
        private static partial Regex GeneratedRegex();
#endif
        public override string ToString()
        {
            var sb = new StringBuilder();

            sb.AppendLine($"TicketVersion: {TicketVersion}");
            sb.AppendLine($"SerialId: {SerialId}");
            sb.AppendLine($"IssuerId: {IssuerId}");
            sb.AppendLine($"IssuedDate: {IssuedDate}");
            sb.AppendLine($"ExpiryDate: {ExpiryDate}");
            sb.AppendLine($"UserId: {UserId}");
            sb.AppendLine($"Username: {Username}");
            sb.AppendLine($"Country: {Country}");
            sb.AppendLine($"Domain: {Domain}");
            sb.AppendLine($"ServiceId: {ServiceId}");
            sb.AppendLine($"TitleId: {TitleId}");
            sb.AppendLine($"StatusHeader: {StatusHeader}");
            sb.AppendLine($"Age: {Age}");
            sb.AppendLine($"Status: {Status}");
            sb.AppendLine($"StatusValue: {StatusValue}");
            sb.AppendLine($"StatusDuration: {StatusDuration}");
            sb.AppendLine($"Dob: {Dob}");
            sb.AppendLine($"Cookie: {(Cookie != null ? BitConverter.ToString(Cookie).Replace("-", string.Empty) : "null")}");
            sb.AppendLine($"ExtraDataVer40: {(ExtraDataVer40 != null ? BitConverter.ToString(ExtraDataVer40).Replace("-", string.Empty) : "null")}");
            sb.AppendLine($"TicketLength: {TicketLength}");
            sb.AppendLine($"SignatureIdentifier: {SignatureIdentifier}");
            sb.AppendLine($"SignatureData: {(SignatureData != null ? BitConverter.ToString(SignatureData).Replace("-", string.Empty) : "null")}");
            sb.AppendLine($"Message: {(Message != null ? BitConverter.ToString(Message).Replace("-", string.Empty) : "null")}");
            sb.AppendLine($"HashedMessage: {(HashedMessage != null ? BitConverter.ToString(HashedMessage).Replace("-", string.Empty) : "null")}");
            sb.AppendLine($"HashName: {HashName}");
            sb.AppendLine($"CurveName: {CurveName}");
            sb.AppendLine($"R: {R}");
            sb.AppendLine($"S: {S}");
            sb.AppendLine($"Valid: {Valid}");

            return sb.ToString();
        }

        private enum Datatype : ushort
        {
            Empty = 0,
            UInt = 1,
            ULong = 2,
            String = 4,
            Time = 7,
            Binary = 8,
            Body = 0x3000,
            Footer = 0x3002,
            EntitlementList = 0x3010,
            Cookie = 0x3012
        }

        private enum Sectiontype : byte
        {
            Body = 0,
            Footer = 2,
            EntitlementList = 16,
            DateOfBirth = 17,
            Cookie = 18,
        }
    }
}