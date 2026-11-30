using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace KSPCoop.Shared
{
    public class NetPacket
    {
        public PacketType Type { get; set; }
        public byte[] Payload { get; set; }

        public NetPacket(PacketType type, byte[] payload)
        {
            Type = type;
            Payload = payload ?? Array.Empty<byte>();
        }
    }

    /// <summary>
    /// Zero-dependency binary packet serializer and TCP stream framing helper.
    /// Frame format: [4-byte int32 length][1-byte PacketType][N-byte payload].
    /// </summary>
    public static class PacketSerializer
    {
        public const int MaxPacketSize = 16 * 1024 * 1024; // 16 MB for full Career/Vessel ConfigNode snapshots
        public const int ProtocolVersion = 13;

        public static byte[] FramePacket(PacketType type, Action<BinaryWriter> writePayload)
        {
            using (var ms = new MemoryStream())
            using (var bw = new BinaryWriter(ms, Encoding.UTF8))
            {
                bw.Write(0); // placeholder for length
                bw.Write((byte)type);
                writePayload?.Invoke(bw);
                bw.Flush();

                byte[] buffer = ms.ToArray();
                int bodyLength = buffer.Length - 4;
                byte[] lenBytes = BitConverter.GetBytes(bodyLength);
                Buffer.BlockCopy(lenBytes, 0, buffer, 0, 4);
                return buffer;
            }
        }

        public static NetPacket ReadFramedPacket(Stream stream)
        {
            byte[] lenBuf = ReadExact(stream, 4);
            if (lenBuf == null) return null;

            int bodyLength = BitConverter.ToInt32(lenBuf, 0);
            if (bodyLength <= 0 || bodyLength > MaxPacketSize)
                throw new InvalidDataException($"Invalid packet length: {bodyLength}");

            byte[] body = ReadExact(stream, bodyLength);
            if (body == null) return null;

            PacketType type = (PacketType)body[0];
            byte[] payload = new byte[bodyLength - 1];
            if (payload.Length > 0)
                Buffer.BlockCopy(body, 1, payload, 0, payload.Length);

            return new NetPacket(type, payload);
        }

        private static byte[] ReadExact(Stream stream, int count)
        {
            byte[] buffer = new byte[count];
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read == 0) return null;
                offset += read;
            }
            return buffer;
        }

        public static void WriteString(BinaryWriter bw, string value)
        {
            bw.Write(value ?? string.Empty);
        }

        // --- Handshake & TimeSync ---

        public static byte[] SerializeHandshakeRequest(string playerName, string password, int protocolVersion = ProtocolVersion, string dlcInfo = "", CoopGameMode gameMode = CoopGameMode.Unknown)
        {
            return FramePacket(PacketType.HandshakeRequest, bw =>
            {
                WriteString(bw, playerName);
                WriteString(bw, password);
                bw.Write(protocolVersion);
                WriteString(bw, dlcInfo);
                bw.Write((byte)gameMode);
            });
        }

        public static void DeserializeHandshakeRequest(byte[] payload, out string playerName, out string password, out int protocolVersion, out string dlcInfo)
        {
            CoopGameMode ignored;
            DeserializeHandshakeRequest(payload, out playerName, out password, out protocolVersion, out dlcInfo, out ignored);
        }

        public static void DeserializeHandshakeRequest(byte[] payload, out string playerName, out string password, out int protocolVersion, out string dlcInfo, out CoopGameMode gameMode)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                playerName = br.ReadString();
                password = ms.Position < ms.Length ? br.ReadString() : string.Empty;
                protocolVersion = (ms.Position + 4 <= ms.Length) ? br.ReadInt32() : 0;
                dlcInfo = ms.Position < ms.Length ? br.ReadString() : string.Empty;
                gameMode = ms.Position < ms.Length ? (CoopGameMode)br.ReadByte() : CoopGameMode.Unknown;
            }
        }

        public static byte[] SerializeHandshakeResponse(bool success, string message, int playerId, double serverUtc, float warpRate, int warpIndex, bool isPhysicsWarp, CoopGameMode gameMode = CoopGameMode.Unknown)
        {
            return FramePacket(PacketType.HandshakeResponse, bw =>
            {
                bw.Write(success);
                WriteString(bw, message);
                bw.Write(playerId);
                bw.Write(serverUtc);
                bw.Write(warpRate);
                bw.Write(warpIndex);
                bw.Write(isPhysicsWarp);
                bw.Write((byte)gameMode);
            });
        }

        public static void DeserializeHandshakeResponse(byte[] payload, out bool success, out string message, out int playerId, out double serverUtc, out float warpRate, out int warpIndex, out bool isPhysicsWarp)
        {
            CoopGameMode ignored;
            DeserializeHandshakeResponse(payload, out success, out message, out playerId, out serverUtc, out warpRate, out warpIndex, out isPhysicsWarp, out ignored);
        }

        public static void DeserializeHandshakeResponse(byte[] payload, out bool success, out string message, out int playerId, out double serverUtc, out float warpRate, out int warpIndex, out bool isPhysicsWarp, out CoopGameMode gameMode)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                success = br.ReadBoolean();
                message = br.ReadString();
                playerId = br.ReadInt32();
                serverUtc = br.ReadDouble();
                warpRate = br.ReadSingle();
                warpIndex = ms.Position < ms.Length ? br.ReadInt32() : 0;
                isPhysicsWarp = ms.Position < ms.Length && br.ReadBoolean();
                gameMode = ms.Position < ms.Length ? (CoopGameMode)br.ReadByte() : CoopGameMode.Unknown;
            }
        }

        public static byte[] SerializeTimeSync(double serverUtc, float warpRate, int warpIndex, bool isPhysicsWarp)
        {
            return FramePacket(PacketType.TimeSync, bw =>
            {
                bw.Write(serverUtc);
                bw.Write(warpRate);
                bw.Write(warpIndex);
                bw.Write(isPhysicsWarp);
            });
        }

        public static void DeserializeTimeSync(byte[] payload, out double serverUtc, out float warpRate, out int warpIndex, out bool isPhysicsWarp)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                serverUtc = br.ReadDouble();
                warpRate = br.ReadSingle();
                warpIndex = ms.Position < ms.Length ? br.ReadInt32() : 0;
                isPhysicsWarp = ms.Position < ms.Length && br.ReadBoolean();
            }
        }

        // --- Player List ---

        public static byte[] SerializePlayerList(ICollection<PlayerInfo> players)
        {
            return FramePacket(PacketType.PlayerListUpdate, bw =>
            {
                bw.Write(players.Count);
                foreach (var p in players)
                {
                    bw.Write(p.PlayerId);
                    WriteString(bw, p.PlayerName);
                    WriteString(bw, p.SceneName);
                    WriteString(bw, p.ActiveVesselId);
                    WriteString(bw, p.ActiveVesselName);
                    bw.Write((byte)p.RoleInActiveVessel);
                    bw.Write(p.PingMs);
                }
            });
        }

        public static List<PlayerInfo> DeserializePlayerList(byte[] payload)
        {
            var list = new List<PlayerInfo>();
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                int count = br.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    list.Add(new PlayerInfo
                    {
                        PlayerId = br.ReadInt32(),
                        PlayerName = br.ReadString(),
                        SceneName = br.ReadString(),
                        ActiveVesselId = br.ReadString(),
                        ActiveVesselName = br.ReadString(),
                        RoleInActiveVessel = (CoPilotRole)br.ReadByte(),
                        PingMs = br.ReadInt32()
                    });
                }
            }
            return list;
        }

        public static byte[] SerializeChatMessage(string sender, string text, bool isSystem = false)
        {
            return FramePacket(PacketType.ChatMessage, bw =>
            {
                WriteString(bw, sender ?? string.Empty);
                WriteString(bw, text ?? string.Empty);
                bw.Write(isSystem);
            });
        }

        public static void DeserializeChatMessage(byte[] payload, out string sender, out string text, out bool isSystem)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                sender = br.ReadString();
                text = br.ReadString();
                isSystem = br.ReadBoolean();
            }
        }

        public static byte[] SerializePing(long timestamp)
        {
            return FramePacket(PacketType.Ping, bw => bw.Write(timestamp));
        }

        public static long DeserializePing(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                return br.ReadInt64();
            }
        }

        // --- Career Snapshot & Delta ---

        public static byte[] SerializeCareerSnapshot(CareerStateSnapshot snap)
        {
            return FramePacket(PacketType.CareerFullSnapshot, bw =>
            {
                bw.Write(snap.Revision);
                bw.Write(snap.Funds);
                bw.Write(snap.Science);
                bw.Write(snap.Reputation);

                bw.Write(snap.UnlockedTechIds.Count);
                foreach (var t in snap.UnlockedTechIds) WriteString(bw, t);

                bw.Write(snap.FacilityLevels.Count);
                foreach (var kv in snap.FacilityLevels)
                {
                    WriteString(bw, kv.Key);
                    bw.Write(kv.Value);
                }

                bw.Write(snap.Contracts.Count);
                foreach (var c in snap.Contracts)
                {
                    WriteString(bw, c.ContractId);
                    WriteString(bw, c.Title);
                    WriteString(bw, c.State);
                    WriteString(bw, c.SerializedNode);
                }

                bw.Write(snap.Kerbals.Count);
                foreach (var k in snap.Kerbals)
                {
                    WriteKerbal(bw, k);
                }

                bw.Write(snap.ScienceSubjects.Count);
                foreach (var s in snap.ScienceSubjects)
                {
                    WriteString(bw, s.SubjectId);
                    WriteString(bw, s.SerializedNode);
                }

                bw.Write(snap.CompletedMilestones.Count);
                foreach (var m in snap.CompletedMilestones)
                    WriteString(bw, m);
            });
        }

        public static CareerStateSnapshot DeserializeCareerSnapshot(byte[] payload)
        {
            var snap = new CareerStateSnapshot();
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                snap.Revision = br.ReadInt64();
                snap.Funds = br.ReadDouble();
                snap.Science = br.ReadSingle();
                snap.Reputation = br.ReadSingle();

                int techCount = br.ReadInt32();
                for (int i = 0; i < techCount; i++) snap.UnlockedTechIds.Add(br.ReadString());

                int facCount = br.ReadInt32();
                for (int i = 0; i < facCount; i++)
                {
                    string k = br.ReadString();
                    float v = br.ReadSingle();
                    snap.FacilityLevels[k] = v;
                }

                int conCount = br.ReadInt32();
                for (int i = 0; i < conCount; i++)
                {
                    snap.Contracts.Add(new ContractRecord
                    {
                        ContractId = br.ReadString(),
                        Title = br.ReadString(),
                        State = br.ReadString(),
                        SerializedNode = br.ReadString()
                    });
                }

                int kerbalCount = br.ReadInt32();
                for (int i = 0; i < kerbalCount; i++)
                {
                    snap.Kerbals.Add(ReadKerbal(br));
                }

                if (ms.Position + 4 <= ms.Length)
                {
                    int scienceCount = br.ReadInt32();
                    for (int i = 0; i < scienceCount; i++)
                    {
                        snap.ScienceSubjects.Add(new ScienceSubjectRecord
                        {
                            SubjectId = br.ReadString(),
                            SerializedNode = br.ReadString()
                        });
                    }
                }

                if (ms.Position + 4 <= ms.Length)
                {
                    int milCount = br.ReadInt32();
                    for (int i = 0; i < milCount; i++)
                        snap.CompletedMilestones.Add(br.ReadString());
                }
            }
            return snap;
        }

        private static void WriteKerbal(BinaryWriter bw, KerbalRecord k)
        {
            WriteString(bw, k.Name);
            WriteString(bw, k.Trait);
            WriteString(bw, k.Gender);
            WriteString(bw, k.RosterStatus);
            bw.Write(k.Experience);
            bw.Write(k.ExperiencePoints);
            bw.Write(k.Courage);
            bw.Write(k.Stupidity);
            bw.Write(k.IsVeteran);
            WriteString(bw, k.FlightLogNode);
        }

        private static KerbalRecord ReadKerbal(BinaryReader br)
        {
            return new KerbalRecord
            {
                Name = br.ReadString(),
                Trait = br.ReadString(),
                Gender = br.ReadString(),
                RosterStatus = br.ReadString(),
                Experience = br.ReadInt32(),
                ExperiencePoints = br.ReadSingle(),
                Courage = br.ReadSingle(),
                Stupidity = br.ReadSingle(),
                IsVeteran = br.ReadBoolean(),
                FlightLogNode = br.ReadString()
            };
        }

        public static byte[] SerializeKerbalRoster(IList<KerbalRecord> kerbals)
        {
            return FramePacket(PacketType.KerbalRosterSync, bw =>
            {
                bw.Write(kerbals.Count);
                for (int i = 0; i < kerbals.Count; i++)
                    WriteKerbal(bw, kerbals[i]);
            });
        }

        public static List<KerbalRecord> DeserializeKerbalRoster(byte[] payload)
        {
            var list = new List<KerbalRecord>();
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                int count = br.ReadInt32();
                for (int i = 0; i < count; i++)
                    list.Add(ReadKerbal(br));
            }
            return list;
        }

        public static byte[] SerializeCareerDelta(CareerDeltaPacket delta)
        {
            return FramePacket(PacketType.CareerDelta, bw =>
            {
                bw.Write(delta.BaseRevision);
                bw.Write(delta.NewRevision);
                bw.Write(delta.SourcePlayerId);
                bw.Write((byte)delta.DeltaType);
                bw.Write((byte)delta.Reason);
                bw.Write(delta.NumericDelta);
                WriteString(bw, delta.StringKey);
                WriteString(bw, delta.StringPayload);
            });
        }

        public static CareerDeltaPacket DeserializeCareerDelta(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                return new CareerDeltaPacket
                {
                    BaseRevision = br.ReadInt64(),
                    NewRevision = br.ReadInt64(),
                    SourcePlayerId = br.ReadInt32(),
                    DeltaType = (CareerDeltaType)br.ReadByte(),
                    Reason = (CareerTransactionReason)br.ReadByte(),
                    NumericDelta = br.ReadDouble(),
                    StringKey = br.ReadString(),
                    StringPayload = br.ReadString()
                };
            }
        }

        // --- Co-Pilot Input & Discrete Actions ---

        public static byte[] SerializeCoPilotInput(VesselControlInput inp)
        {
            return FramePacket(PacketType.CoPilotInput, bw =>
            {
                bw.Write(inp.PlayerId);
                WriteString(bw, inp.VesselId);
                bw.Write(inp.SequenceNumber);
                bw.Write(inp.ClientTimestampUtc);
                bw.Write(inp.Pitch);
                bw.Write(inp.Yaw);
                bw.Write(inp.Roll);
                bw.Write(inp.X);
                bw.Write(inp.Y);
                bw.Write(inp.Z);
                bw.Write(inp.WheelSteer);
                bw.Write(inp.WheelThrottle);
                bw.Write(inp.MainThrottle);
                bw.Write(inp.HasThrottleOverride);
            });
        }

        public static VesselControlInput DeserializeCoPilotInput(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                return new VesselControlInput
                {
                    PlayerId = br.ReadInt32(),
                    VesselId = br.ReadString(),
                    SequenceNumber = br.ReadInt64(),
                    ClientTimestampUtc = br.ReadDouble(),
                    Pitch = br.ReadSingle(),
                    Yaw = br.ReadSingle(),
                    Roll = br.ReadSingle(),
                    X = br.ReadSingle(),
                    Y = br.ReadSingle(),
                    Z = br.ReadSingle(),
                    WheelSteer = br.ReadSingle(),
                    WheelThrottle = br.ReadSingle(),
                    MainThrottle = br.ReadSingle(),
                    HasThrottleOverride = br.ReadBoolean()
                };
            }
        }

        public static byte[] SerializeCoPilotAction(DiscreteActionPacket act)
        {
            return FramePacket(PacketType.CoPilotAction, bw =>
            {
                bw.Write(act.PlayerId);
                WriteString(bw, act.VesselId);
                bw.Write((byte)act.Action);
                bw.Write(act.Parameter);
                bw.Write(act.State);
            });
        }

        public static DiscreteActionPacket DeserializeCoPilotAction(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                return new DiscreteActionPacket
                {
                    PlayerId = br.ReadInt32(),
                    VesselId = br.ReadString(),
                    Action = (DiscreteVesselAction)br.ReadByte(),
                    Parameter = br.ReadInt32(),
                    State = br.ReadBoolean()
                };
            }
        }

        // --- Vessels (Proto & State) ---

        private static byte[] CompressUtf8(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<byte>();
            byte[] raw = Encoding.UTF8.GetBytes(text);
            using (var ms = new MemoryStream())
            {
                using (var gz = new GZipStream(ms, CompressionLevel.Fastest, leaveOpen: true))
                {
                    gz.Write(raw, 0, raw.Length);
                }
                return ms.ToArray();
            }
        }

        private static string DecompressUtf8(byte[] compressed)
        {
            if (compressed == null || compressed.Length == 0) return string.Empty;
            using (var input = new MemoryStream(compressed))
            using (var gz = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new MemoryStream())
            {
                gz.CopyTo(output);
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }

        public static byte[] SerializeVesselProto(VesselProtoPacket vp)
        {
            byte[] gzBytes = CompressUtf8(vp.ProtoNodeText);
            return FramePacket(PacketType.VesselProtoSync, bw =>
            {
                WriteString(bw, vp.VesselId);
                WriteString(bw, vp.VesselName);
                WriteString(bw, vp.VesselType);
                WriteString(bw, vp.BodyName ?? string.Empty);
                bw.Write(vp.ModifiedUtc);
                bw.Write(gzBytes.Length);
                bw.Write(gzBytes);
            });
        }

        public static VesselProtoPacket DeserializeVesselProto(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                var vp = new VesselProtoPacket
                {
                    VesselId = br.ReadString(),
                    VesselName = br.ReadString(),
                    VesselType = br.ReadString(),
                    BodyName = br.ReadString(),
                    ModifiedUtc = br.ReadDouble()
                };
                int gzLen = br.ReadInt32();
                byte[] gzBytes = gzLen > 0 ? br.ReadBytes(gzLen) : Array.Empty<byte>();
                vp.ProtoNodeText = DecompressUtf8(gzBytes);
                return vp;
            }
        }

        public static byte[] SerializeVesselState(VesselStatePacket v)
        {
            return FramePacket(PacketType.VesselStateUpdate, bw =>
            {
                WriteString(bw, v.VesselId);
                WriteString(bw, v.VesselName);
                bw.Write(v.OwnerPlayerId);
                bw.Write(v.SequenceNumber);
                bw.Write(v.UniversalTime);
                bw.Write(v.PingSec);
                bw.Write(v.MissionTime);
                bw.Write((byte)v.SyncMode);
                bw.Write(v.BodyIndex);
                WriteString(bw, v.BodyName ?? string.Empty);
                WriteString(bw, v.Situation);
                WriteString(bw, v.LandedAt);
                bw.Write(v.Latitude);
                bw.Write(v.Longitude);
                bw.Write(v.Altitude);

                bw.Write(v.SemiMajorAxis);
                bw.Write(v.Eccentricity);
                bw.Write(v.Inclination);
                bw.Write(v.LongitudeOfAscendingNode);
                bw.Write(v.ArgumentOfPeriapsis);
                bw.Write(v.MeanAnomalyAtEpoch);
                bw.Write(v.Epoch);

                bw.Write(v.PosX); bw.Write(v.PosY); bw.Write(v.PosZ);
                bw.Write(v.VelX); bw.Write(v.VelY); bw.Write(v.VelZ);
                bw.Write(v.RotX); bw.Write(v.RotY); bw.Write(v.RotZ); bw.Write(v.RotW);
                bw.Write(v.AngVelX); bw.Write(v.AngVelY); bw.Write(v.AngVelZ);

                bw.Write(v.MainThrottle);
                bw.Write(v.CurrentStage);
                bw.Write(v.SasEnabled);
                bw.Write(v.RcsEnabled);
                bw.Write(v.GearDown);
                bw.Write(v.LightsOn);
                bw.Write(v.BrakesOn);
                bw.Write(v.LiquidFuelRatio);
                bw.Write(v.OxidizerRatio);
                bw.Write(v.ElectricChargeRatio);
                bw.Write(v.MonoPropellantRatio);
            });
        }

        public static VesselStatePacket DeserializeVesselState(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                return new VesselStatePacket
                {
                    VesselId = br.ReadString(),
                    VesselName = br.ReadString(),
                    OwnerPlayerId = br.ReadInt32(),
                    SequenceNumber = br.ReadInt64(),
                    UniversalTime = br.ReadDouble(),
                    PingSec = br.ReadSingle(),
                    MissionTime = br.ReadDouble(),
                    SyncMode = (VesselSyncMode)br.ReadByte(),
                    BodyIndex = br.ReadInt32(),
                    BodyName = br.ReadString(),
                    Situation = br.ReadString(),
                    LandedAt = br.ReadString(),
                    Latitude = br.ReadDouble(),
                    Longitude = br.ReadDouble(),
                    Altitude = br.ReadDouble(),

                    SemiMajorAxis = br.ReadDouble(),
                    Eccentricity = br.ReadDouble(),
                    Inclination = br.ReadDouble(),
                    LongitudeOfAscendingNode = br.ReadDouble(),
                    ArgumentOfPeriapsis = br.ReadDouble(),
                    MeanAnomalyAtEpoch = br.ReadDouble(),
                    Epoch = br.ReadDouble(),

                    PosX = br.ReadDouble(), PosY = br.ReadDouble(), PosZ = br.ReadDouble(),
                    VelX = br.ReadDouble(), VelY = br.ReadDouble(), VelZ = br.ReadDouble(),
                    RotX = br.ReadSingle(), RotY = br.ReadSingle(), RotZ = br.ReadSingle(), RotW = br.ReadSingle(),
                    AngVelX = br.ReadSingle(), AngVelY = br.ReadSingle(), AngVelZ = br.ReadSingle(),

                    MainThrottle = br.ReadSingle(),
                    CurrentStage = br.ReadInt32(),
                    SasEnabled = br.ReadBoolean(),
                    RcsEnabled = br.ReadBoolean(),
                    GearDown = br.ReadBoolean(),
                    LightsOn = br.ReadBoolean(),
                    BrakesOn = br.ReadBoolean(),
                    LiquidFuelRatio = br.ReadSingle(),
                    OxidizerRatio = br.ReadSingle(),
                    ElectricChargeRatio = br.ReadSingle(),
                    MonoPropellantRatio = br.ReadSingle()
                };
            }
        }

        public static byte[] SerializeVesselDockMerge(VesselDockMergePacket pkt)
        {
            return FramePacket(PacketType.VesselDockMerge, bw =>
            {
                WriteString(bw, pkt.SurvivingVesselId);
                WriteString(bw, pkt.AbsorbedVesselId);
                bw.Write(pkt.InitiatorPlayerId);
                bool hasProto = pkt.MergedProto != null;
                bw.Write(hasProto);
                if (hasProto)
                {
                    WriteString(bw, pkt.MergedProto.VesselId);
                    WriteString(bw, pkt.MergedProto.VesselName);
                    WriteString(bw, pkt.MergedProto.VesselType);
                    bw.Write(pkt.MergedProto.ModifiedUtc);
                    WriteString(bw, pkt.MergedProto.ProtoNodeText);
                }
            });
        }

        public static VesselDockMergePacket DeserializeVesselDockMerge(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                var pkt = new VesselDockMergePacket
                {
                    SurvivingVesselId = br.ReadString(),
                    AbsorbedVesselId = br.ReadString(),
                    InitiatorPlayerId = br.ReadInt32()
                };
                if (br.ReadBoolean())
                {
                    pkt.MergedProto = new VesselProtoPacket
                    {
                        VesselId = br.ReadString(),
                        VesselName = br.ReadString(),
                        VesselType = br.ReadString(),
                        ModifiedUtc = br.ReadDouble(),
                        ProtoNodeText = br.ReadString()
                    };
                }
                return pkt;
            }
        }

        // --- Time & Warp ---

        public static byte[] SerializeWarpState(WarpStatePacket w)
        {
            return FramePacket(PacketType.WarpStateUpdate, bw =>
            {
                bw.Write(w.ServerUtc);
                bw.Write(w.CurrentWarpIndex);
                bw.Write(w.CurrentWarpRate);
                bw.Write(w.IsPhysicsWarp);
                bw.Write(w.ProposedWarpIndex);
                bw.Write(w.ProposedIsPhysicsWarp);
                bw.Write(w.ProposerPlayerId);
                bw.Write((byte)w.VoteStatus);
                bw.Write(w.VotesFor);
                bw.Write(w.VotesRequired);
            });
        }

        public static WarpStatePacket DeserializeWarpState(byte[] payload)
        {
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                return new WarpStatePacket
                {
                    ServerUtc = br.ReadDouble(),
                    CurrentWarpIndex = br.ReadInt32(),
                    CurrentWarpRate = br.ReadSingle(),
                    IsPhysicsWarp = br.ReadBoolean(),
                    ProposedWarpIndex = br.ReadInt32(),
                    ProposedIsPhysicsWarp = br.ReadBoolean(),
                    ProposerPlayerId = br.ReadInt32(),
                    VoteStatus = (WarpVoteStatus)br.ReadByte(),
                    VotesFor = br.ReadInt32(),
                    VotesRequired = br.ReadInt32()
                };
            }
        }

        // --- Per-Vessel Science Data ---

        public static byte[] SerializeVesselScienceData(VesselScienceDataPacket pkt)
        {
            var records = pkt?.Records ?? new List<ScienceModuleRecord>();
            return FramePacket(PacketType.VesselScienceData, bw =>
            {
                WriteString(bw, pkt?.VesselId ?? string.Empty);
                bw.Write(pkt?.SourcePlayerId ?? 0);
                bw.Write(records.Count);
                for (int i = 0; i < records.Count; i++)
                {
                    ScienceModuleRecord r = records[i];
                    if (r == null)
                    {
                        bw.Write(0u);
                        bw.Write(-1);
                        bw.Write((byte)ScienceModuleKind.ModuleScienceExperiment);
                        bw.Write(0);
                        continue;
                    }
                    bw.Write(r.PartFlightId);
                    bw.Write(r.ModuleIndex);
                    bw.Write((byte)r.Kind);
                    bw.Write(r.DataStored);
                    bw.Write(r.StoredScience);
                    var nodes = r.ScienceDataNodes ?? new List<string>();
                    bw.Write(nodes.Count);
                    for (int n = 0; n < nodes.Count; n++)
                        WriteString(bw, nodes[n] ?? string.Empty);
                }
            });
        }

        public static VesselScienceDataPacket DeserializeVesselScienceData(byte[] payload)
        {
            var pkt = new VesselScienceDataPacket();
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                pkt.VesselId = br.ReadString();
                pkt.SourcePlayerId = br.ReadInt32();
                int count = br.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    var rec = new ScienceModuleRecord
                    {
                        PartFlightId = br.ReadUInt32(),
                        ModuleIndex = br.ReadInt32(),
                        Kind = (ScienceModuleKind)br.ReadByte()
                    };
                    rec.DataStored = br.ReadSingle();
                    rec.StoredScience = br.ReadSingle();
                    int nodeCount = br.ReadInt32();
                    for (int n = 0; n < nodeCount; n++)
                    {
                        rec.ScienceDataNodes.Add(br.ReadString());
                    }
                    rec.DataHash = ComputeScienceDataHash(rec.Kind, rec.ScienceDataNodes,
                        rec.DataStored, rec.StoredScience, rec.Kind == ScienceModuleKind.ModuleScienceLab);
                    pkt.Records.Add(rec);
                }
            }
            return pkt;
        }

        /// <summary>
        /// Stable hash for a set of serialized ScienceData nodes plus optional lab floats.
        /// Used for change detection and echo suppression. Order-sensitive and culture-invariant.
        /// </summary>
        public static string ComputeScienceDataHash(ScienceModuleKind kind, IList<string> nodes)
        {
            return ComputeScienceDataHash(kind, nodes, 0f, 0f, false);
        }

        public static string ComputeScienceDataHash(ScienceModuleKind kind, IList<string> nodes, float dataStored, float storedScience, bool includeLabFloats)
        {
            var sb = new StringBuilder(128);
            sb.Append((byte)kind).Append('|');
            if (includeLabFloats)
            {
                sb.Append(dataStored.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|');
                sb.Append(storedScience.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('|');
            }
            if (nodes != null)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    sb.Append(nodes[i] ?? string.Empty).Append(';');
                }
            }

            unchecked
            {
                ulong h = 1469598103934665603UL;
                string s = sb.ToString();
                for (int i = 0; i < s.Length; i++)
                {
                    h ^= s[i];
                    h *= 1099511628211UL;
                }
                return h.ToString("x16");
            }
        }

        // --- Generic Per-Part Resource Amounts ---

        public static byte[] SerializeVesselResourceData(VesselResourceDataPacket pkt)
        {
            var records = pkt?.Records ?? new List<ResourceAmountRecord>();
            return FramePacket(PacketType.VesselResourceData, bw =>
            {
                WriteString(bw, pkt?.VesselId ?? string.Empty);
                bw.Write(pkt?.SourcePlayerId ?? 0);
                bw.Write(records.Count);
                for (int i = 0; i < records.Count; i++)
                {
                    ResourceAmountRecord r = records[i];
                    if (r == null)
                    {
                        bw.Write(0u);
                        WriteString(bw, string.Empty);
                        bw.Write(0.0);
                        bw.Write(0.0);
                        continue;
                    }
                    bw.Write(r.PartFlightId);
                    WriteString(bw, r.ResourceName ?? string.Empty);
                    bw.Write(r.Amount);
                    bw.Write(r.MaxAmount);
                }
            });
        }

        public static VesselResourceDataPacket DeserializeVesselResourceData(byte[] payload)
        {
            var pkt = new VesselResourceDataPacket();
            using (var ms = new MemoryStream(payload))
            using (var br = new BinaryReader(ms, Encoding.UTF8))
            {
                pkt.VesselId = br.ReadString();
                pkt.SourcePlayerId = br.ReadInt32();
                int count = br.ReadInt32();
                for (int i = 0; i < count; i++)
                {
                    var rec = new ResourceAmountRecord
                    {
                        PartFlightId = br.ReadUInt32(),
                        ResourceName = br.ReadString(),
                        Amount = br.ReadDouble(),
                        MaxAmount = br.ReadDouble()
                    };
                    rec.DataHash = ComputeResourceHash(rec.PartFlightId, rec.ResourceName, rec.Amount, rec.MaxAmount);
                    pkt.Records.Add(rec);
                }
            }
            return pkt;
        }

        /// <summary>
        /// Deterministic hash over part flight ID, resource name, amount and max.
        /// Integer part is always included so a change from 0.0 to 99.99 is always detected;
        /// the fractional part is rounded to reduce float noise from physics. Culture-invariant.
        /// </summary>
        public static string ComputeResourceHash(uint partFlightId, string resourceName, double amount, double maxAmount)
        {
            var sb = new StringBuilder(64);
            sb.Append(partFlightId.ToString(System.Globalization.CultureInfo.InvariantCulture)).Append('|');
            sb.Append(resourceName ?? string.Empty).Append('|');
            sb.Append(amount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)).Append('|');
            sb.Append(maxAmount.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));

            unchecked
            {
                ulong h = 1469598103934665603UL;
                string s = sb.ToString();
                for (int i = 0; i < s.Length; i++)
                {
                    h ^= s[i];
                    h *= 1099511628211UL;
                }
                return h.ToString("x16");
            }
        }
    }
}
