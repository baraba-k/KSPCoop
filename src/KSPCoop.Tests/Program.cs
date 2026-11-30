using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using KSPCoop.Shared;

namespace KSPCoop.Tests
{
    internal static class Program
    {
        private static int _passed = 0;
        private static int _failed = 0;

        private static void Assert(bool condition, string testName)
        {
            if (condition)
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"[PASS] {testName}");
                Console.ResetColor();
                _passed++;
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[FAIL] {testName}");
                Console.ResetColor();
                _failed++;
            }
        }

        private static void Main(string[] args)
        {
            Console.WriteLine("=================================================");
            Console.WriteLine("  Running KSP Career Co-op Multiplayer Tests     ");
            Console.WriteLine("=================================================");

            TestCareerChecksumAndDesync();
            TestCoPilotInputMixer();
            TestWarpConsensusManager();
            TestPacketFramingAndSerialization();
            TestVesselStateGeodeticAndShutdown();
            TestChatPingAndBodyNameSerialization();
            TestContractProgressDeltaSerialization();
            TestScienceSubjectSerialization();
            TestServerClientEndToEnd();
            TestEmbeddedHostPasswordAndSeed();
            TestAtmosphericWarpLockAndSceneProtoSync();
            TestVesselRemoveClearsPlayerListAndDockMerge();
            TestProtocolVersionHandoffDedupAndDiskPersistence();
            TestCultureParityGZipProtoAndDlcHandshake();
            TestObserverHijackBlockedAndMilestoneSync();
            TestAntiGriefVesselRemoveAndDisconnectPadCleanup();
            TestUpdateVersionHelper();
            TestSceneAuthorityReleaseAndStaleStateReject();
            TestReconnectNoDuplicateVessels();
            TestVesselScienceDataRoundtrip();
            TestVesselScienceDataServerRelayAndLateJoin();
            TestVesselResourceDataRoundtrip();
            TestVesselResourceDataServerRelayLateJoinAndAuthority();

            Console.WriteLine("=================================================");
            Console.WriteLine($"Results: {_passed} Passed, {_failed} Failed.");
            Console.WriteLine("=================================================");

            if (_failed > 0)
            {
                Environment.Exit(1);
            }
        }

        private static void TestCareerChecksumAndDesync()
        {
            Console.WriteLine("\n--- Testing Career Checksum & Desync Detection ---");

            var snap1 = new CareerStateSnapshot
            {
                Revision = 10,
                Funds = 125000.50,
                Science = 450.2f,
                Reputation = 75.0f
            };
            snap1.UnlockedTechIds.Add("basicRocketry");
            snap1.UnlockedTechIds.Add("survivability");
            snap1.FacilityLevels["VAB"] = 2.0f;
            snap1.Contracts.Add(new ContractRecord { ContractId = "c1", Title = "Orbit Kerbin", State = "Active" });

            var snap2 = new CareerStateSnapshot
            {
                Revision = 10,
                Funds = 125000.50,
                Science = 450.2f,
                Reputation = 75.0f
            };
            snap2.UnlockedTechIds.Add("survivability");
            snap2.UnlockedTechIds.Add("basicRocketry");
            snap2.FacilityLevels["VAB"] = 2.0f;
            snap2.Contracts.Add(new ContractRecord { ContractId = "c1", Title = "Orbit Kerbin", State = "Active" });

            string hash1 = snap1.ComputeChecksum();
            string hash2 = snap2.ComputeChecksum();
            Assert(hash1 == hash2, "Deterministic Checksum Parity (Order Agnostic)");

            snap2.Funds += 1.0;
            string hash3 = snap2.ComputeChecksum();
            Assert(hash1 != hash3, "Checksum Mismatch on Funds Divergence");
        }

        private static void TestCoPilotInputMixer()
        {
            Console.WriteLine("\n--- Testing Co-Pilot Input Blending & Permissions ---");

            Assert(CoPilotInputMixer.CanPerformAction(CoPilotRole.Pilot, DiscreteVesselAction.Stage), "Pilot can Stage");
            Assert(!CoPilotInputMixer.CanPerformAction(CoPilotRole.CoPilot, DiscreteVesselAction.Stage), "Co-Pilot cannot Stage");
            Assert(!CoPilotInputMixer.CanPerformAction(CoPilotRole.Engineer, DiscreteVesselAction.Stage), "Engineer cannot Stage");
            Assert(CoPilotInputMixer.CanPerformAction(CoPilotRole.Engineer, DiscreteVesselAction.ActionGroup), "Engineer can trigger Action Groups");
            Assert(!CoPilotInputMixer.CanPerformAction(CoPilotRole.Observer, DiscreteVesselAction.ToggleLights), "Observer cannot toggle Lights");

            var p1 = new VesselControlInput { Pitch = 0.6f, Roll = -0.4f, MainThrottle = 0.8f, HasThrottleOverride = true };
            var p2 = new VesselControlInput { Pitch = 0.5f, Roll = 0.2f, MainThrottle = 0.4f, HasThrottleOverride = true };

            var inputs = new List<KeyValuePair<CoPilotRole, VesselControlInput>>
            {
                new KeyValuePair<CoPilotRole, VesselControlInput>(CoPilotRole.Pilot, p1),
                new KeyValuePair<CoPilotRole, VesselControlInput>(CoPilotRole.CoPilot, p2)
            };

            VesselControlInput blended = CoPilotInputMixer.BlendInputs("vessel_test", inputs, 0f);
            Assert(Math.Abs(blended.Pitch - 1.0f) < 0.001f, "Pitch Clamped to 1.0");
            Assert(Math.Abs(blended.Roll - (-0.2f)) < 0.001f, "Roll Mixed Sum -0.2");
            Assert(Math.Abs(blended.MainThrottle - 0.6f) < 0.001f, "Throttle Averaged to 0.6");
        }

        private static void TestWarpConsensusManager()
        {
            Console.WriteLine("\n--- Testing Warp Consensus Manager ---");

            var mgr = new WarpConsensusManager();
            var players = new List<int> { 1, 2 };

            WarpStatePacket p = mgr.ProposeWarp(1, 2, false, players);
            Assert(p.VoteStatus == WarpVoteStatus.Voting, "Multi-player Warp Proposal Enters Voting State");
            Assert(Math.Abs(mgr.CurrentWarpRate - 1f) < 0.001f, "Warp Rate Remains 1x Before Consensus");

            p = mgr.CastVote(2, true, players);
            Assert(p.VoteStatus == WarpVoteStatus.Approved, "Warp Approved Upon Unanimous Agreement");
            Assert(Math.Abs(mgr.CurrentWarpRate - 10f) < 0.001f, "Warp Rate Advanced to 10x");

            p = mgr.ProposeWarp(2, 0, false, players);
            Assert(p.VoteStatus == WarpVoteStatus.Approved, "Instant Emergency Warp-Down Without Voting");
            Assert(Math.Abs(mgr.CurrentWarpRate - 1f) < 0.001f, "Warp Rate Dropped to 1x Immediately");

            // Test disconnect mid-vote
            mgr.ProposeWarp(1, 2, true, players);
            p = mgr.OnPlayerDisconnected(2, new List<int> { 1 });
            Assert(p.VoteStatus == WarpVoteStatus.Approved && mgr.IsPhysicsWarp, "Disconnect Re-evaluates Active Vote Cleanly");
        }

        private static void TestPacketFramingAndSerialization()
        {
            Console.WriteLine("\n--- Testing Binary Packet Framing & Serialization ---");

            var delta = new CareerDeltaPacket
            {
                BaseRevision = 5,
                NewRevision = 6,
                SourcePlayerId = 1,
                DeltaType = CareerDeltaType.FundsChanged,
                Reason = CareerTransactionReason.ContractReward,
                NumericDelta = 45000.0,
                StringKey = "contract-guid-1234",
                StringPayload = "SOME_CONFIG_NODE_DATA"
            };

            byte[] framed = PacketSerializer.SerializeCareerDelta(delta);
            Assert(framed.Length > 5, "Framed Packet Length > Header");

            using (var ms = new MemoryStream(framed))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                Assert(pkt != null, "ReadFramedPacket Successfully Parsed");
                Assert(pkt.Type == PacketType.CareerDelta, "Packet Type Matches CareerDelta");

                CareerDeltaPacket unpacked = PacketSerializer.DeserializeCareerDelta(pkt.Payload);
                Assert(unpacked.NewRevision == 6, "Revision Matched");
                Assert(Math.Abs(unpacked.NumericDelta - 45000.0) < 0.001, "Numeric Delta Matched");
                Assert(unpacked.StringKey == "contract-guid-1234", "StringKey Matched");
            }
        }

        private static void TestVesselStateGeodeticAndShutdown()
        {
            Console.WriteLine("\n--- Testing Geodetic Coordinates & Server Shutdown ---");

            var state = new VesselStatePacket
            {
                VesselId = Guid.NewGuid().ToString(),
                VesselName = "KerbalX",
                OwnerPlayerId = 1,
                UniversalTime = 12345.67,
                MissionTime = 42.0,
                SyncMode = VesselSyncMode.PhysicsBubble,
                BodyIndex = 1, // Kerbin
                Situation = "PRELAUNCH",
                LandedAt = "LaunchPad",
                Latitude = -0.0972,
                Longitude = -74.5577,
                Altitude = 68.2,
                MainThrottle = 1.0f,
                SasEnabled = true
            };

            byte[] framed = PacketSerializer.SerializeVesselState(state);
            Assert(framed != null && framed.Length > 20, "VesselState Packet Framed");

            using (var ms = new MemoryStream(framed))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                Assert(pkt != null && pkt.Type == PacketType.VesselStateUpdate, "VesselState Type Parsed");

                VesselStatePacket unpacked = PacketSerializer.DeserializeVesselState(pkt.Payload);
                Assert(unpacked.VesselName == "KerbalX", "Vessel Name Matched");
                Assert(Math.Abs(unpacked.Latitude - (-0.0972)) < 0.0001, "Latitude Coordinate Preserved");
                Assert(Math.Abs(unpacked.Longitude - (-74.5577)) < 0.0001, "Longitude Coordinate Preserved");
                Assert(Math.Abs(unpacked.Altitude - 68.2) < 0.001, "Altitude Preserved");
                Assert(unpacked.Situation == "PRELAUNCH", "Situation Preserved");
                Assert(unpacked.LandedAt == "LaunchPad", "LandedAt Preserved");
            }

            // Test ServerShutdown Packet
            byte[] shutdownPkt = PacketSerializer.FramePacket(PacketType.ServerShutdown, bw =>
            {
                PacketSerializer.WriteString(bw, "Host left the game");
            });

            using (var ms = new MemoryStream(shutdownPkt))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                Assert(pkt != null && pkt.Type == PacketType.ServerShutdown, "ServerShutdown Type Parsed");
                using (var payloadMs = new MemoryStream(pkt.Payload))
                using (var br = new BinaryReader(payloadMs, System.Text.Encoding.UTF8))
                {
                    string reason = br.ReadString();
                    Assert(reason == "Host left the game", "ServerShutdown Reason Matched");
                }
            }
        }

        private static void TestChatPingAndBodyNameSerialization()
        {
            Console.WriteLine("\n--- Testing Chat, Ping, PlayerList & Body Name Serialization ---");

            byte[] chatFramed = PacketSerializer.SerializeChatMessage("РђР»РёСЃР°", "РџСЂРёРІРµС‚, <b>РјРёСЂ</b>", false);
            using (var ms = new MemoryStream(chatFramed))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                Assert(pkt != null && pkt.Type == PacketType.ChatMessage, "Chat Message Type Parsed");
                PacketSerializer.DeserializeChatMessage(pkt.Payload, out string sender, out string text, out bool system);
                Assert(sender == "РђР»РёСЃР°" && text == "РџСЂРёРІРµС‚, <b>РјРёСЂ</b>" && !system, "Chat Message Roundtrip");
            }

            long timestamp = DateTime.UtcNow.Ticks;
            using (var ms = new MemoryStream(PacketSerializer.SerializePing(timestamp)))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                Assert(pkt != null && pkt.Type == PacketType.Ping, "Ping Type Parsed");
                Assert(PacketSerializer.DeserializePing(pkt.Payload) == timestamp, "Ping Timestamp Preserved");
            }

            var players = new List<PlayerInfo>
            {
                new PlayerInfo { PlayerId = 1, PlayerName = "РђР»РёСЃР°", PingMs = 87 },
                new PlayerInfo { PlayerId = 2, PlayerName = "Bob", PingMs = -1 }
            };
            using (var ms = new MemoryStream(PacketSerializer.SerializePlayerList(players)))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                List<PlayerInfo> unpacked = PacketSerializer.DeserializePlayerList(pkt.Payload);
                Assert(unpacked.Count == 2 && unpacked[0].PingMs == 87 && unpacked[1].PingMs == -1, "PlayerList Ping Roundtrip");
            }

            var state = new VesselStatePacket
            {
                VesselId = "body-1",
                VesselName = "DunaShip",
                OwnerPlayerId = 1,
                BodyIndex = 0,
                BodyName = "Duna",
                Situation = "ORBITING"
            };
            using (var ms = new MemoryStream(PacketSerializer.SerializeVesselState(state)))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                VesselStatePacket unpacked = PacketSerializer.DeserializeVesselState(pkt.Payload);
                Assert(unpacked.BodyName == "Duna", "VesselState BodyName Roundtrip");
            }

            var proto = new VesselProtoPacket
            {
                VesselId = "body-2",
                VesselName = "JoolShip",
                VesselType = "Ship",
                BodyName = "Jool",
                ProtoNodeText = "VESSEL {}"
            };
            using (var ms = new MemoryStream(PacketSerializer.SerializeVesselProto(proto)))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                VesselProtoPacket unpacked = PacketSerializer.DeserializeVesselProto(pkt.Payload);
                Assert(unpacked.BodyName == "Jool" && unpacked.ProtoNodeText == "VESSEL {}", "VesselProto BodyName Roundtrip");
            }
        }

        private static void TestContractProgressDeltaSerialization()
        {
            Console.WriteLine("\n--- Testing Contract Progress Delta Serialization ---");
            string node = "CONTRACT\n{\n\tguid = 11111111-1111-1111-1111-111111111111\n\tstate = Active\n\tPARAM\n\t{\n\t\tname = ReachAltitude\n\t\tstate = Complete\n\t}\n}";
            byte[] framed = PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = 7,
                DeltaType = CareerDeltaType.ContractProgress,
                StringKey = "11111111-1111-1111-1111-111111111111",
                StringPayload = node
            });

            using (var ms = new MemoryStream(framed))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                Assert(pkt != null && pkt.Type == PacketType.CareerDelta, "ContractProgress Delta Framed");
                CareerDeltaPacket delta = PacketSerializer.DeserializeCareerDelta(pkt.Payload);
                Assert(delta.DeltaType == CareerDeltaType.ContractProgress, "ContractProgress Type Preserved");
                Assert(delta.StringKey == "11111111-1111-1111-1111-111111111111" && delta.StringPayload == node, "ContractProgress Payload Preserved");
            }
        }

        private static void TestScienceSubjectSerialization()
        {
            Console.WriteLine("\n--- Testing Science Subject Serialization ---");
            var snapshot = new CareerStateSnapshot
            {
                Revision = 9,
                Funds = 1000,
                Science = 42.5f,
                Reputation = 10
            };
            snapshot.ScienceSubjects.Add(new ScienceSubjectRecord
            {
                SubjectId = "mysteryGoo@KerbinSrfLanded",
                SerializedNode = "SUBJECT { id = mysteryGoo@KerbinSrfLanded science = 5.5 }"
            });

            using (var ms = new MemoryStream(PacketSerializer.SerializeCareerSnapshot(snapshot)))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                CareerStateSnapshot unpacked = PacketSerializer.DeserializeCareerSnapshot(pkt.Payload);
                Assert(unpacked.ScienceSubjects.Count == 1, "Science Subject Snapshot Count");
                Assert(unpacked.ScienceSubjects[0].SubjectId == "mysteryGoo@KerbinSrfLanded", "Science Subject ID Preserved");
                Assert(unpacked.ScienceSubjects[0].SerializedNode.Contains("science = 5.5"), "Science Subject Node Preserved");
            }

            byte[] delta = PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
            {
                BaseRevision = 9,
                DeltaType = CareerDeltaType.ScienceSubject,
                StringKey = "mysteryGoo@KerbinSrfLanded",
                StringPayload = "SUBJECT { science = 5.5 }"
            });
            using (var ms = new MemoryStream(delta))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                CareerDeltaPacket unpacked = PacketSerializer.DeserializeCareerDelta(pkt.Payload);
                Assert(unpacked.DeltaType == CareerDeltaType.ScienceSubject && unpacked.StringKey.Contains("mysteryGoo"), "Science Subject Delta Roundtrip");
            }
        }

        private static void TestServerClientEndToEnd()
        {
            Console.WriteLine("\n--- Testing Server-Client Networking End-to-End ---");

            var server = new CoopServer("127.0.0.1", 0, string.Empty);
            server.Start();

            try
            {
                using (var tcp1 = new TcpClient())
                using (var tcp2 = new TcpClient())
                {
                    tcp1.Connect("127.0.0.1", server.BoundPort);
                    tcp2.Connect("127.0.0.1", server.BoundPort);

                    var stream1 = tcp1.GetStream();
                    var stream2 = tcp2.GetStream();

                    byte[] hs1 = PacketSerializer.SerializeHandshakeRequest("Pilot1", string.Empty);
                    stream1.Write(hs1, 0, hs1.Length);

                    NetPacket p1_resp = PacketSerializer.ReadFramedPacket(stream1);
                    PacketSerializer.DeserializeHandshakeResponse(p1_resp.Payload, out bool ok1, out _, out int id1, out _, out _, out _, out _);
                    Assert(p1_resp.Type == PacketType.HandshakeResponse && ok1 && id1 > 0, "Client 1 Handshake Acknowledged");

                    NetPacket p1_snap = PacketSerializer.ReadFramedPacket(stream1);
                    Assert(p1_snap.Type == PacketType.CareerFullSnapshot, "Client 1 Received Initial Career Snapshot");

                    byte[] hs2 = PacketSerializer.SerializeHandshakeRequest("CoPilot2", string.Empty);
                    stream2.Write(hs2, 0, hs2.Length);

                    NetPacket p2_resp = PacketSerializer.ReadFramedPacket(stream2);
                    PacketSerializer.DeserializeHandshakeResponse(p2_resp.Payload, out bool ok2, out _, out int id2, out _, out _, out _, out _);
                    Assert(p2_resp.Type == PacketType.HandshakeResponse && ok2 && id2 > id1, "Client 2 Handshake Acknowledged");

                    byte[] deltaPkt = PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                    {
                        DeltaType = CareerDeltaType.FundsChanged,
                        NumericDelta = 10000.0
                    });
                    stream1.Write(deltaPkt, 0, deltaPkt.Length);

                    bool receivedDelta = false;
                    for (int i = 0; i < 6; i++)
                    {
                        NetPacket pkt = PacketSerializer.ReadFramedPacket(stream2);
                        if (pkt != null && pkt.Type == PacketType.CareerDelta)
                        {
                            var d = PacketSerializer.DeserializeCareerDelta(pkt.Payload);
                            if (d.DeltaType == CareerDeltaType.FundsChanged && Math.Abs(d.NumericDelta - 10000.0) < 0.001)
                            {
                                receivedDelta = true;
                                break;
                            }
                        }
                    }
                    Assert(receivedDelta, "Client 2 Received Authoritative Career Delta Broadcast from Server");
                }
            }
            finally
            {
                server.Stop();
            }
        }

        private static void TestEmbeddedHostPasswordAndSeed()
        {
            Console.WriteLine("\n--- Testing Embedded Host Password Auth & Initial Seed ---");

            var server = new CoopServer("127.0.0.1", 0, "kerbal123");
            var seededCareer = new CareerStateSnapshot
            {
                Revision = 5,
                Funds = 99999.0,
                Science = 123.5f,
                Reputation = 42.0f
            };
            seededCareer.UnlockedTechIds.Add("start");
            var seededVessels = new List<VesselProtoPacket>
            {
                new VesselProtoPacket
                {
                    VesselId = Guid.NewGuid().ToString(),
                    VesselName = "Mun Explorer I",
                    VesselType = "Ship",
                    ModifiedUtc = 500.0,
                    ProtoNodeText = "VESSEL { name = Mun Explorer I }"
                }
            };
            server.SeedInitialState(seededCareer, 500.0, seededVessels);
            server.Start();

            try
            {
                // 1. Attempt connection with wrong password
                using (var badTcp = new TcpClient())
                {
                    badTcp.Connect("127.0.0.1", server.BoundPort);
                    var badStream = badTcp.GetStream();
                    byte[] badHs = PacketSerializer.SerializeHandshakeRequest("Intruder", "wrongpass");
                    badStream.Write(badHs, 0, badHs.Length);

                    NetPacket resp = PacketSerializer.ReadFramedPacket(badStream);
                    PacketSerializer.DeserializeHandshakeResponse(resp.Payload, out bool ok, out string msg, out _, out _, out _, out _, out _);
                    Assert(resp.Type == PacketType.HandshakeResponse && !ok && msg.Contains("password"), "Wrong Password Rejected Cleanly");
                }

                // 2. Attempt connection with valid password and verify seeded state
                using (var goodTcp = new TcpClient())
                {
                    goodTcp.Connect("127.0.0.1", server.BoundPort);
                    var goodStream = goodTcp.GetStream();
                    byte[] goodHs = PacketSerializer.SerializeHandshakeRequest("Friend", "kerbal123");
                    goodStream.Write(goodHs, 0, goodHs.Length);

                    NetPacket resp = PacketSerializer.ReadFramedPacket(goodStream);
                    PacketSerializer.DeserializeHandshakeResponse(resp.Payload, out bool ok, out _, out int pid, out double ut, out _, out _, out _);
                    Assert(ok && pid > 0 && Math.Abs(ut - 500.0) < 0.001, "Valid Password Accepted with Seeded UT");

                    NetPacket snapPkt = PacketSerializer.ReadFramedPacket(goodStream);
                    var snap = PacketSerializer.DeserializeCareerSnapshot(snapPkt.Payload);
                    Assert(Math.Abs(snap.Funds - 99999.0) < 0.001 && snap.UnlockedTechIds.Contains("start"), "Seeded Career Snapshot Received");

                    NetPacket vesselPkt = PacketSerializer.ReadFramedPacket(goodStream);
                    Assert(vesselPkt.Type == PacketType.VesselProtoSync, "Seeded Vessel Proto Packet Received");
                    var vp = PacketSerializer.DeserializeVesselProto(vesselPkt.Payload);
                    Assert(vp.VesselName == "Mun Explorer I", "Seeded Vessel Name Matched");
                }
            }
            finally
            {
                server.Stop();
            }
        }

        private static void TestAtmosphericWarpLockAndSceneProtoSync()
        {
            Console.WriteLine();
            Console.WriteLine("--- Testing Atmospheric Warp Lock & Scene Proto Sync ---");

            var server = new CoopServer("127.0.0.1", 0, "testpass");
            server.SeedInitialState(new CareerStateSnapshot { Revision = 2 }, 100.0, new[]
            {
                new VesselProtoPacket { VesselId = "atmo-ship-1", VesselName = "Kerbal One", VesselType = "Ship" }
            });
            server.Start();

            try
            {
                using (var c1 = new TcpClient())
                using (var c2 = new TcpClient())
                {
                    c1.Connect("127.0.0.1", server.BoundPort);
                    var s1 = c1.GetStream();
                    byte[] hs1 = PacketSerializer.SerializeHandshakeRequest("Pilot1", "testpass");
                    s1.Write(hs1, 0, hs1.Length);
                    PacketSerializer.ReadFramedPacket(s1); // HandshakeResponse
                    PacketSerializer.ReadFramedPacket(s1); // CareerSnapshot
                    PacketSerializer.ReadFramedPacket(s1); // VesselProto

                    c2.Connect("127.0.0.1", server.BoundPort);
                    var s2 = c2.GetStream();
                    byte[] hs2 = PacketSerializer.SerializeHandshakeRequest("Pilot2", "testpass");
                    s2.Write(hs2, 0, hs2.Length);
                    PacketSerializer.ReadFramedPacket(s2); // HandshakeResponse
                    PacketSerializer.ReadFramedPacket(s2); // CareerSnapshot
                    PacketSerializer.ReadFramedPacket(s2); // VesselProto
                    PacketSerializer.ReadFramedPacket(s1); // PlayerList broadcast

                    // 1. Pilot1 informs server that it is flying in atmosphere
                    byte[] scenePkt = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "FLIGHT");
                        PacketSerializer.WriteString(bw, "atmo-ship-1");
                        PacketSerializer.WriteString(bw, "Kerbal One");
                    });
                    s1.Write(scenePkt, 0, scenePkt.Length);

                    var state = new VesselStatePacket
                    {
                        VesselId = "atmo-ship-1",
                        VesselName = "Kerbal One",
                        OwnerPlayerId = 1,
                        Situation = "FLYING",
                        Altitude = 3500.0,
                        Latitude = -0.1,
                        Longitude = -74.5
                    };
                    byte[] statePkt = PacketSerializer.SerializeVesselState(state);
                    s1.Write(statePkt, 0, statePkt.Length);

                    System.Threading.Thread.Sleep(60);

                    // 2. Pilot2 attempts to propose on-rails warp (e.g. index 3 = 50x warp, isPhys = false)
                    byte[] warpProposePkt = PacketSerializer.FramePacket(PacketType.WarpVotePropose, bw =>
                    {
                        bw.Write(3);     // 50x warp
                        bw.Write(false); // standard on-rails warp
                    });
                    s2.Write(warpProposePkt, 0, warpProposePkt.Length);

                    NetPacket warpResp = null;
                    while (s2.DataAvailable)
                    {
                        warpResp = PacketSerializer.ReadFramedPacket(s2);
                        if (warpResp.Type == PacketType.WarpStateUpdate) break;
                    }
                    if (warpResp == null || warpResp.Type != PacketType.WarpStateUpdate)
                    {
                        warpResp = PacketSerializer.ReadFramedPacket(s2);
                    }

                    Assert(warpResp.Type == PacketType.WarpStateUpdate, "Warp State Packet Returned");
                    var warpState = PacketSerializer.DeserializeWarpState(warpResp.Payload);
                    Assert(warpState.VoteStatus == WarpVoteStatus.Rejected, "Atmospheric Standard Warp Strictly Rejected");

                    // 3. Pilot2 transitions scene to FLIGHT and receives full ProtoVessel universe
                    byte[] p2Scene = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "FLIGHT");
                        PacketSerializer.WriteString(bw, "");
                        PacketSerializer.WriteString(bw, "");
                    });
                    s2.Write(p2Scene, 0, p2Scene.Length);

                    System.Threading.Thread.Sleep(60);
                    bool receivedProtoOnTransition = false;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselProtoSync)
                        {
                            receivedProtoOnTransition = true;
                            var vp = PacketSerializer.DeserializeVesselProto(pkt.Payload);
                            Assert(vp.VesselId == "atmo-ship-1", "Vessel Proto Relayed on Scene Transition");
                            break;
                        }
                    }
                    Assert(receivedProtoOnTransition, "Scene Transition Relays All ProtoVessels");
                }
            }
            finally
            {
                server.Stop();
            }
        }

        private static void TestVesselRemoveClearsPlayerListAndDockMerge()
        {
            Console.WriteLine("\n--- Testing Crashed Vessel PlayerList Clear & Docking Merge ---");

            var server = new CoopServer("127.0.0.1", 0, string.Empty);
            server.Start();

            try
            {
                using (var c1 = new TcpClient())
                using (var c2 = new TcpClient())
                {
                    c1.Connect("127.0.0.1", server.BoundPort);
                    c2.Connect("127.0.0.1", server.BoundPort);
                    var s1 = c1.GetStream();
                    var s2 = c2.GetStream();

                    s1.Write(PacketSerializer.SerializeHandshakeRequest("Pilot1", ""), 0, PacketSerializer.SerializeHandshakeRequest("Pilot1", "").Length);
                    PacketSerializer.ReadFramedPacket(s1); // Handshake
                    PacketSerializer.ReadFramedPacket(s1); // Career

                    s2.Write(PacketSerializer.SerializeHandshakeRequest("Pilot2", ""), 0, PacketSerializer.SerializeHandshakeRequest("Pilot2", "").Length);
                    PacketSerializer.ReadFramedPacket(s2); // Handshake
                    PacketSerializer.ReadFramedPacket(s2); // Career

                    // Register two vessels
                    var vpA = new VesselProtoPacket { VesselId = "ship-A", VesselName = "Alpha", VesselType = "Ship", ProtoNodeText = "VESSEL {}" };
                    var vpB = new VesselProtoPacket { VesselId = "ship-B", VesselName = "Beta", VesselType = "Ship", ProtoNodeText = "VESSEL {}" };
                    byte[] bA = PacketSerializer.SerializeVesselProto(vpA);
                    byte[] bB = PacketSerializer.SerializeVesselProto(vpB);
                    s1.Write(bA, 0, bA.Length);
                    s2.Write(bB, 0, bB.Length);

                    byte[] sc1 = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "FLIGHT");
                        PacketSerializer.WriteString(bw, "ship-A");
                        PacketSerializer.WriteString(bw, "Alpha");
                    });
                    byte[] sc2 = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "FLIGHT");
                        PacketSerializer.WriteString(bw, "ship-B");
                        PacketSerializer.WriteString(bw, "Beta");
                    });
                    s1.Write(sc1, 0, sc1.Length);
                    s2.Write(sc2, 0, sc2.Length);
                    System.Threading.Thread.Sleep(60);

                    // Drain old packets
                    while (s1.DataAvailable) PacketSerializer.ReadFramedPacket(s1);
                    while (s2.DataAvailable) PacketSerializer.ReadFramedPacket(s2);

                    // 1. Docking merge: ship-B docks into ship-A
                    var mergePkt = new VesselDockMergePacket
                    {
                        SurvivingVesselId = "ship-A",
                        AbsorbedVesselId = "ship-B",
                        InitiatorPlayerId = 1,
                        MergedProto = new VesselProtoPacket { VesselId = "ship-A", VesselName = "Alpha+Beta Station", VesselType = "Station", ProtoNodeText = "VESSEL {}" }
                    };
                    byte[] mb = PacketSerializer.SerializeVesselDockMerge(mergePkt);
                    s1.Write(mb, 0, mb.Length);
                    // Send duplicate merge from client 2 (tests server idempotency!)
                    s2.Write(mb, 0, mb.Length);
                    System.Threading.Thread.Sleep(80);

                    int mergeBroadcastCountOnS2 = 0;
                    bool pilot2MovedToShipAAsCoPilot = false;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselDockMerge)
                        {
                            mergeBroadcastCountOnS2++;
                        }
                        else if (pkt.Type == PacketType.PlayerListUpdate)
                        {
                            var plist = PacketSerializer.DeserializePlayerList(pkt.Payload);
                            var p2 = plist.Find(x => x.PlayerName == "Pilot2");
                            if (p2 != null && p2.ActiveVesselId == "ship-A" && p2.RoleInActiveVessel == CoPilotRole.CoPilot)
                                pilot2MovedToShipAAsCoPilot = true;
                        }
                    }
                    Assert(mergeBroadcastCountOnS2 == 1, "Docking Merge Is Strictly Idempotent");
                    Assert(pilot2MovedToShipAAsCoPilot, "Docked Pilot2 Auto-Joined Surviving Ship as CoPilot");

                    // 2. Crash / Destroy ship-A -> Server clears ActiveVesselId for ALL players on ship-A!
                    byte[] rem = PacketSerializer.FramePacket(PacketType.VesselRemove, bw =>
                    {
                        PacketSerializer.WriteString(bw, "ship-A");
                        bw.Write(true);
                    });
                    s1.Write(rem, 0, rem.Length);
                    System.Threading.Thread.Sleep(60);

                    bool destroyedFlagPreserved = false;
                    bool playerListCleared = false;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselRemove)
                        {
                            using (var ms = new MemoryStream(pkt.Payload))
                            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                            {
                                string vid = br.ReadString();
                                bool isDest = ms.Position < ms.Length && br.ReadBoolean();
                                if (vid == "ship-A" && isDest) destroyedFlagPreserved = true;
                            }
                        }
                        else if (pkt.Type == PacketType.PlayerListUpdate)
                        {
                            var plist = PacketSerializer.DeserializePlayerList(pkt.Payload);
                            if (plist.TrueForAll(x => string.IsNullOrEmpty(x.ActiveVesselId)))
                                playerListCleared = true;
                        }
                    }
                    Assert(destroyedFlagPreserved, "VesselRemove Preserves isDestroyed Flag");
                    Assert(playerListCleared, "VesselRemove Clears ActiveVesselId From PlayerList");
                }
            }
            finally
            {
                server.Stop();
            }
        }

        private static void TestProtocolVersionHandoffDedupAndDiskPersistence()
        {
            Console.WriteLine("\n--- Testing Protocol Version, Handoff, Contract Dedup & Disk Persistence ---");

            string tempFile = Path.Combine(Path.GetTempPath(), $"kspcoop_test_{Guid.NewGuid():N}.dat");
            var server = new CoopServer("127.0.0.1", 0, string.Empty);
            server.PersistenceFilePath = tempFile;
            server.Start();

            try
            {
                // 1. E3 Protocol version mismatch rejected cleanly
                using (var badTcp = new TcpClient())
                {
                    badTcp.Connect("127.0.0.1", server.BoundPort);
                    var bs = badTcp.GetStream();
                    byte[] badHs = PacketSerializer.SerializeHandshakeRequest("OldClient", "", protocolVersion: 1);
                    bs.Write(badHs, 0, badHs.Length);
                    NetPacket resp = PacketSerializer.ReadFramedPacket(bs);
                    PacketSerializer.DeserializeHandshakeResponse(resp.Payload, out bool ok, out string msg, out _, out _, out _, out _, out _);
                    Assert(!ok && msg.Contains("Incompatible"), "Outdated Protocol Version Rejected Cleanly");
                }

                // 2. D1/D2 Simultaneous ContractReward & ContractCompleted deduplication + A2 Pilot Handoff
                using (var c1 = new TcpClient())
                using (var c2 = new TcpClient())
                {
                    c1.Connect("127.0.0.1", server.BoundPort);
                    c2.Connect("127.0.0.1", server.BoundPort);
                    var s1 = c1.GetStream();
                    var s2 = c2.GetStream();

                    byte[] hs1 = PacketSerializer.SerializeHandshakeRequest("Pilot1", "");
                    byte[] hs2 = PacketSerializer.SerializeHandshakeRequest("Pilot2", "");
                    s1.Write(hs1, 0, hs1.Length);
                    PacketSerializer.ReadFramedPacket(s1); PacketSerializer.ReadFramedPacket(s1);
                    s2.Write(hs2, 0, hs2.Length);
                    PacketSerializer.ReadFramedPacket(s2); PacketSerializer.ReadFramedPacket(s2);

                    byte[] reward1 = PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                    {
                        DeltaType = CareerDeltaType.FundsChanged,
                        Reason = CareerTransactionReason.ContractReward,
                        NumericDelta = 50000.0
                    });
                    byte[] reward2 = PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket
                    {
                        DeltaType = CareerDeltaType.FundsChanged,
                        Reason = CareerTransactionReason.ContractReward,
                        NumericDelta = 50000.0
                    });
                    s1.Write(reward1, 0, reward1.Length);
                    s2.Write(reward2, 0, reward2.Length);
                    System.Threading.Thread.Sleep(60);
                    Assert(Math.Abs(server.Career.Funds - 75000.0) < 0.01, "Simultaneous ContractReward Deduplicated (75000, not 125000)");

                    // Handoff test: Pilot1 owns ship-H, Pilot2 requests Pilot role -> authority transfers to Pilot2
                    byte[] vpH = PacketSerializer.SerializeVesselProto(new VesselProtoPacket { VesselId = "ship-H", VesselName = "HandoffShip", VesselType = "Ship", ProtoNodeText = "VESSEL {}" });
                    s1.Write(vpH, 0, vpH.Length);
                    System.Threading.Thread.Sleep(40);
                    while (s2.DataAvailable) PacketSerializer.ReadFramedPacket(s2);

                    byte[] handoffPkt = PacketSerializer.FramePacket(PacketType.CoPilotRoleAssign, bw =>
                    {
                        PacketSerializer.WriteString(bw, "ship-H");
                        bw.Write(3); // PlayerId of Pilot2 (1=bad, 2=Pilot1, 3=Pilot2)
                        bw.Write((byte)CoPilotRole.Pilot);
                    });
                    s2.Write(handoffPkt, 0, handoffPkt.Length);
                    System.Threading.Thread.Sleep(60);

                    bool authorityTransferredToP2 = false;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselAuthorityUpdate)
                        {
                            using (var ms = new MemoryStream(pkt.Payload))
                            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                            {
                                string vid = br.ReadString();
                                int owner = br.ReadInt32();
                                if (vid == "ship-H" && owner == 3) authorityTransferredToP2 = true;
                            }
                        }
                    }
                    Assert(authorityTransferredToP2, "Pilot Handoff Transfers Vessel Authority to New Pilot");
                }
            }
            finally
            {
                server.Stop();
            }

            // 3. D3 Disk Persistence: load saved file into fresh server instance
            var server2 = new CoopServer("127.0.0.1", 0, string.Empty);
            bool loaded = server2.LoadStateFromDisk(tempFile);
            Assert(loaded && Math.Abs(server2.Career.Funds - 75000.0) < 0.01, "Server Disk Persistence Restored Funds & Vessels");
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }

        private static void TestCultureParityGZipProtoAndDlcHandshake()
        {
            Console.WriteLine("\n--- Testing Culture Parity (ru-RU vs en-US), GZip Proto & DLC Mismatch ---");

            // 1. K1 Culture parity
            var snap = new CareerStateSnapshot { Funds = 12345.67, Science = 42.5f, Reputation = 18.3f };
            snap.FacilityLevels["LaunchPad"] = 0.5f;

            var origCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            string hashEn, hashRu;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("en-US");
                hashEn = snap.ComputeChecksum();
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");
                hashRu = snap.ComputeChecksum();
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = origCulture;
            }
            Assert(hashEn == hashRu, "Checksum Identical Across en-US and ru-RU Cultures");

            // 2. G2 + K2 GZip compression & Cyrillic UTF-8 roundtrip
            var bigText = new System.Text.StringBuilder("VESSEL { name = Р’РѕСЃС‚РѕРє-1 ");
            for (int i = 0; i < 4000; i++)
                bigText.Append("PART { name = fuelTankSmallFlat amount = 100 } ");
            bigText.Append("}");
            string rawProtoText = bigText.ToString();
            var vp = new VesselProtoPacket
            {
                VesselId = "gzip-ship-1",
                VesselName = "Р’РѕСЃС‚РѕРє-1",
                VesselType = "Ship",
                ModifiedUtc = 100.0,
                ProtoNodeText = rawProtoText
            };
            byte[] compressedFramed = PacketSerializer.SerializeVesselProto(vp);
            Assert(compressedFramed.Length < rawProtoText.Length / 4, $"GZip Compressed Proto ({compressedFramed.Length} < {rawProtoText.Length / 4})");

            using (var ms = new MemoryStream(compressedFramed))
            {
                NetPacket pkt = PacketSerializer.ReadFramedPacket(ms);
                var unpacked = PacketSerializer.DeserializeVesselProto(pkt.Payload);
                Assert(unpacked.VesselName == "Р’РѕСЃС‚РѕРє-1" && unpacked.ProtoNodeText == rawProtoText, "GZip Proto & Cyrillic UTF-8 Roundtrip Exact");
            }

            // 3. G1 DLC mismatch warning in HandshakeResponse
            var srv = new CoopServer("127.0.0.1", 0, string.Empty);
            srv.Start();
            try
            {
                using (var c1 = new TcpClient())
                using (var c2 = new TcpClient())
                {
                    c1.Connect("127.0.0.1", srv.BoundPort);
                    var s1 = c1.GetStream();
                    byte[] h1 = PacketSerializer.SerializeHandshakeRequest("Host", "", PacketSerializer.ProtocolVersion, "MH,BG");
                    s1.Write(h1, 0, h1.Length);
                    PacketSerializer.ReadFramedPacket(s1);

                    c2.Connect("127.0.0.1", srv.BoundPort);
                    var s2 = c2.GetStream();
                    byte[] h2 = PacketSerializer.SerializeHandshakeRequest("VanillaFriend", "", PacketSerializer.ProtocolVersion, "");
                    s2.Write(h2, 0, h2.Length);
                    NetPacket r2 = PacketSerializer.ReadFramedPacket(s2);
                    PacketSerializer.DeserializeHandshakeResponse(r2.Payload, out bool ok2, out string msg2, out _, out _, out _, out _, out _);
                    Assert(ok2 && msg2.StartsWith("DLC_MISMATCH"), "DLC Mismatch Reported Cleanly in Handshake");
                }
            }
            finally
            {
                srv.Stop();
            }
        }

        private static void TestObserverHijackBlockedAndMilestoneSync()
        {
            Console.WriteLine("\n--- Testing Observer Hijack Block (T1) & Milestone Sync (S1) ---");

            var srv = new CoopServer("127.0.0.1", 0, string.Empty);
            srv.Start();
            try
            {
                using (var c1 = new TcpClient())
                using (var c2 = new TcpClient())
                {
                    c1.Connect("127.0.0.1", srv.BoundPort);
                    c2.Connect("127.0.0.1", srv.BoundPort);
                    var s1 = c1.GetStream();
                    var s2 = c2.GetStream();

                    byte[] h1 = PacketSerializer.SerializeHandshakeRequest("Pilot1", "");
                    byte[] h2 = PacketSerializer.SerializeHandshakeRequest("Spectator2", "");
                    s1.Write(h1, 0, h1.Length);
                    PacketSerializer.ReadFramedPacket(s1); PacketSerializer.ReadFramedPacket(s1);
                    s2.Write(h2, 0, h2.Length);
                    PacketSerializer.ReadFramedPacket(s2); PacketSerializer.ReadFramedPacket(s2);

                    byte[] vp = PacketSerializer.SerializeVesselProto(new VesselProtoPacket { VesselId = "ship-M", VesselName = "LiveShip", VesselType = "Ship", ProtoNodeText = "VESSEL {}" });
                    s1.Write(vp, 0, vp.Length);
                    byte[] sc1 = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "FLIGHT");
                        PacketSerializer.WriteString(bw, "ship-M");
                        PacketSerializer.WriteString(bw, "LiveShip");
                    });
                    s1.Write(sc1, 0, sc1.Length);
                    System.Threading.Thread.Sleep(50);
                    while (s2.DataAvailable) PacketSerializer.ReadFramedPacket(s2);

                    // Spectator2 attempts to steal Pilot role while Pilot1 is actively flying ship-M -> MUST be blocked
                    byte[] hijack = PacketSerializer.FramePacket(PacketType.CoPilotRoleAssign, bw =>
                    {
                        PacketSerializer.WriteString(bw, "ship-M");
                        bw.Write(2);
                        bw.Write((byte)CoPilotRole.Pilot);
                    });
                    s2.Write(hijack, 0, hijack.Length);
                    System.Threading.Thread.Sleep(60);

                    bool hijackSucceeded = false;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselAuthorityUpdate)
                        {
                            using (var ms = new MemoryStream(pkt.Payload))
                            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                            {
                                string vid = br.ReadString();
                                int owner = br.ReadInt32();
                                if (vid == "ship-M" && owner == 2) hijackSucceeded = true;
                            }
                        }
                    }
                    Assert(!hijackSucceeded, "Spectator Hijack of Live Pilot Blocked");

                    // S1 Milestone idempotency
                    byte[] m1 = PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket { DeltaType = CareerDeltaType.Milestone, StringKey = "RecordsAltitude" });
                    byte[] m2 = PacketSerializer.SerializeCareerDelta(new CareerDeltaPacket { DeltaType = CareerDeltaType.Milestone, StringKey = "RecordsAltitude" });
                    s1.Write(m1, 0, m1.Length);
                    s2.Write(m2, 0, m2.Length);
                    System.Threading.Thread.Sleep(60);

                    int milestoneCountOnS2 = 0;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.CareerDelta)
                        {
                            var d = PacketSerializer.DeserializeCareerDelta(pkt.Payload);
                            if (d.DeltaType == CareerDeltaType.Milestone && d.StringKey == "RecordsAltitude")
                                milestoneCountOnS2++;
                        }
                    }
                    Assert(srv.Career.CompletedMilestones.Contains("RecordsAltitude") && milestoneCountOnS2 == 1, "Milestone Synced Once (Idempotent)");
                }
            }
            finally
            {
                srv.Stop();
            }
        }

        private static void TestAntiGriefVesselRemoveAndDisconnectPadCleanup()
        {
            Console.WriteLine("\n--- Testing Anti-Grief VesselRemove (Y2) & Crash Pad Cleanup (X1) ---");

            var srv = new CoopServer("127.0.0.1", 0, string.Empty);
            srv.Start();
            try
            {
                using (var c2 = new TcpClient())
                {
                    c2.Connect("127.0.0.1", srv.BoundPort);
                    var s2 = c2.GetStream();
                    byte[] h2 = PacketSerializer.SerializeHandshakeRequest("Friend2", "");
                    s2.Write(h2, 0, h2.Length);
                    PacketSerializer.ReadFramedPacket(s2); PacketSerializer.ReadFramedPacket(s2);

                    using (var c1 = new TcpClient())
                    {
                        c1.Connect("127.0.0.1", srv.BoundPort);
                        var s1 = c1.GetStream();
                        byte[] h1 = PacketSerializer.SerializeHandshakeRequest("PadOwner1", "");
                        s1.Write(h1, 0, h1.Length);
                        PacketSerializer.ReadFramedPacket(s1); PacketSerializer.ReadFramedPacket(s1);

                        // Owner1 spawns a PRELAUNCH vessel
                        byte[] vp = PacketSerializer.SerializeVesselProto(new VesselProtoPacket { VesselId = "pad-ship-1", VesselName = "PadRocket", VesselType = "Ship", ProtoNodeText = "VESSEL {}" });
                        s1.Write(vp, 0, vp.Length);
                        byte[] vs = PacketSerializer.SerializeVesselState(new VesselStatePacket
                        {
                            VesselId = "pad-ship-1",
                            VesselName = "PadRocket",
                            OwnerPlayerId = 2,
                            Situation = "PRELAUNCH",
                            LandedAt = "LaunchPad"
                        });
                        s1.Write(vs, 0, vs.Length);
                        System.Threading.Thread.Sleep(50);
                        while (s2.DataAvailable) PacketSerializer.ReadFramedPacket(s2);

                        // Y2: Friend2 attempts to delete Owner1's ship -> MUST be blocked!
                        byte[] griefRem = PacketSerializer.FramePacket(PacketType.VesselRemove, bw =>
                        {
                            PacketSerializer.WriteString(bw, "pad-ship-1");
                            bw.Write(false);
                        });
                        s2.Write(griefRem, 0, griefRem.Length);
                        System.Threading.Thread.Sleep(60);

                        bool griefRemoveBroadcasted = false;
                        while (s1.DataAvailable)
                        {
                            var pkt = PacketSerializer.ReadFramedPacket(s1);
                            if (pkt.Type == PacketType.VesselRemove) griefRemoveBroadcasted = true;
                        }
                        Assert(!griefRemoveBroadcasted, "Unauthorized VesselRemove Blocked (Anti-Griefing Y2)");
                    }

                    // X1: c1 disconnected/crashed while on PRELAUNCH -> server must auto-remove abandoned pad vessel
                    System.Threading.Thread.Sleep(80);
                    bool autoRemovedOnCrash = false;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselRemove)
                        {
                            using (var ms = new MemoryStream(pkt.Payload))
                            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                            {
                                if (br.ReadString() == "pad-ship-1") autoRemovedOnCrash = true;
                            }
                        }
                    }
                    Assert(autoRemovedOnCrash, "Abandoned PRELAUNCH Vessel Auto-Cleaned on Client Crash (X1)");
                }
            }
            finally
            {
                srv.Stop();
            }
        }

        private static void TestUpdateVersionHelper()
        {
            Console.WriteLine("\n--- Testing GitHub Auto-Updater Version & JSON Parsing ---");
            Assert(UpdateVersionHelper.IsNewerVersion("v1.0.1", "1.0.0"), "v1.0.1 > 1.0.0");
            Assert(!UpdateVersionHelper.IsNewerVersion("v1.0.0", "1.0.0"), "v1.0.0 == 1.0.0");
            Assert(!UpdateVersionHelper.IsNewerVersion("v1.0", "1.0.0"), "v1.0 == 1.0.0 normalized");
            Assert(!UpdateVersionHelper.IsNewerVersion("invalid-tag", "1.0.0"), "Invalid tag safely ignored");

            string sampleJson = "{\"tag_name\":\"v1.0.2\",\"assets\":[{\"name\":\"KSPCoop_Release.zip\",\"browser_download_url\":\"https://github.com/baraba-k/KSPCoop/releases/download/v1.0.2/KSPCoop_Release.zip\"}]}";
            bool parsed = UpdateVersionHelper.ParseGitHubLatestReleaseJson(sampleJson, out string tag, out string url);
            Assert(parsed && tag == "v1.0.2" && url.EndsWith("KSPCoop_Release.zip"), "GitHub Release JSON parsed cleanly");

            string splitJson = "{\"tag_name\":\"v1.0.3\",\"assets\":[{\"name\":\"KSPCoop_Client.zip\",\"browser_download_url\":\"https://github.com/baraba-k/KSPCoop/releases/download/v1.0.3/KSPCoop_Client.zip\"},{\"name\":\"KSPCoop_Server_Windows.zip\",\"browser_download_url\":\"https://github.com/baraba-k/KSPCoop/releases/download/v1.0.3/KSPCoop_Server_Windows.zip\"},{\"name\":\"KSPCoop_Server_Linux.zip\",\"browser_download_url\":\"https://github.com/baraba-k/KSPCoop/releases/download/v1.0.3/KSPCoop_Server_Linux.zip\"}]}";
            bool clientParsed = UpdateVersionHelper.ParseGitHubLatestReleaseJson(splitJson, UpdateVersionHelper.ClientAssetName, out _, out string clientUrl);
            bool serverParsed = UpdateVersionHelper.ParseGitHubLatestReleaseJson(splitJson, UpdateVersionHelper.ServerLinuxAssetName, out _, out string serverUrl);
            Assert(clientParsed && clientUrl.EndsWith("KSPCoop_Client.zip"), "Client asset selected from split release");
            Assert(serverParsed && serverUrl.EndsWith("KSPCoop_Server_Linux.zip"), "Linux server asset selected from split release");
        }

        private static void TestSceneAuthorityReleaseAndStaleStateReject()
        {
            Console.WriteLine("\n--- Testing Scene Exit Authority Release & Stale State Rejection ---");
            var srv = new CoopServer("127.0.0.1", 0, string.Empty);
            srv.Start();
            try
            {
                using (var c1 = new TcpClient())
                using (var c2 = new TcpClient())
                {
                    c1.Connect("127.0.0.1", srv.BoundPort);
                    c2.Connect("127.0.0.1", srv.BoundPort);
                    var s1 = c1.GetStream();
                    var s2 = c2.GetStream();

                    s1.Write(PacketSerializer.SerializeHandshakeRequest("PilotA", ""), 0, PacketSerializer.SerializeHandshakeRequest("PilotA", "").Length);
                    PacketSerializer.ReadFramedPacket(s1); PacketSerializer.ReadFramedPacket(s1);
                    s2.Write(PacketSerializer.SerializeHandshakeRequest("PilotB", ""), 0, PacketSerializer.SerializeHandshakeRequest("PilotB", "").Length);
                    PacketSerializer.ReadFramedPacket(s2); PacketSerializer.ReadFramedPacket(s2);

                    byte[] vp = PacketSerializer.SerializeVesselProto(new VesselProtoPacket { VesselId = "orb-1", VesselName = "Orbiter", VesselType = "Ship", ProtoNodeText = "VESSEL {}" });
                    s1.Write(vp, 0, vp.Length);
                    byte[] scFlight = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "FLIGHT");
                        PacketSerializer.WriteString(bw, "orb-1");
                        PacketSerializer.WriteString(bw, "Orbiter");
                    });
                    s1.Write(scFlight, 0, scFlight.Length);

                    // Send SequenceNumber=10, UT=100 then stale SequenceNumber=9, UT=100 -> must be rejected by server!
                    byte[] vsNew = PacketSerializer.SerializeVesselState(new VesselStatePacket { VesselId = "orb-1", VesselName = "Orbiter", OwnerPlayerId = 1, SequenceNumber = 10, UniversalTime = 100.0, Situation = "ORBITING" });
                    byte[] vsStale = PacketSerializer.SerializeVesselState(new VesselStatePacket { VesselId = "orb-1", VesselName = "Orbiter", OwnerPlayerId = 1, SequenceNumber = 9, UniversalTime = 100.0, Situation = "ORBITING" });
                    s1.Write(vsNew, 0, vsNew.Length);
                    s1.Write(vsStale, 0, vsStale.Length);
                    System.Threading.Thread.Sleep(60);

                    int stateCountOnS2 = 0;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselStateUpdate)
                        {
                            var st = PacketSerializer.DeserializeVesselState(pkt.Payload);
                            if (st.VesselId == "orb-1") stateCountOnS2++;
                        }
                    }
                    Assert(stateCountOnS2 == 1, "Stale Out-of-Order VesselState Packet Rejected on Server");

                    // PilotA exits FLIGHT to TRACKSTATION -> server must auto-release authority (owner=0)
                    byte[] scTrack = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "TRACKSTATION");
                        PacketSerializer.WriteString(bw, "");
                        PacketSerializer.WriteString(bw, "");
                    });
                    s1.Write(scTrack, 0, scTrack.Length);
                    System.Threading.Thread.Sleep(60);

                    bool releasedToZero = false;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselAuthorityUpdate)
                        {
                            using (var ms = new MemoryStream(pkt.Payload))
                            using (var br = new BinaryReader(ms, System.Text.Encoding.UTF8))
                            {
                                string vid = br.ReadString();
                                int owner = br.ReadInt32();
                                if (vid == "orb-1" && owner == 0) releasedToZero = true;
                            }
                        }
                    }
                    Assert(releasedToZero, "Vessel Authority Released to 0 When Pilot Exits Flight to Tracking Station");
                }
            }
            finally
            {
                srv.Stop();
            }
        }

        private static void TestReconnectNoDuplicateVessels()
        {
            Console.WriteLine("\n--- Testing Reconnect State Integrity & SequenceNumber Roundtrip ---");

            var stPkt = new VesselStatePacket { VesselId = "seq-1", VesselName = "SeqShip", OwnerPlayerId = 2, SequenceNumber = 42, UniversalTime = 500.0, Situation = "ORBITING" };
            byte[] framed = PacketSerializer.SerializeVesselState(stPkt);
            using (var ms = new MemoryStream(framed))
            {
                NetPacket p = PacketSerializer.ReadFramedPacket(ms);
                var dec = PacketSerializer.DeserializeVesselState(p.Payload);
                Assert(dec.SequenceNumber == 42 && dec.VesselId == "seq-1", "VesselState SequenceNumber 42 Preserved");
            }

            var srv = new CoopServer("127.0.0.1", 0, string.Empty);
            srv.Start();
            try
            {
                using (var c1 = new TcpClient())
                {
                    c1.Connect("127.0.0.1", srv.BoundPort);
                    var s1 = c1.GetStream();
                    byte[] h1 = PacketSerializer.SerializeHandshakeRequest("Reconnector", "");
                    s1.Write(h1, 0, h1.Length);
                    PacketSerializer.ReadFramedPacket(s1); PacketSerializer.ReadFramedPacket(s1);

                    byte[] vp = PacketSerializer.SerializeVesselProto(new VesselProtoPacket { VesselId = "rec-1", VesselName = "ReShip", VesselType = "Ship", ProtoNodeText = "VESSEL {}" });
                    s1.Write(vp, 0, vp.Length);
                    System.Threading.Thread.Sleep(50);
                }

                // Reconnect as a new session and verify server sends exactly 1 VesselProto for rec-1
                using (var c2 = new TcpClient())
                {
                    c2.Connect("127.0.0.1", srv.BoundPort);
                    var s2 = c2.GetStream();
                    byte[] h2 = PacketSerializer.SerializeHandshakeRequest("Reconnector", "");
                    s2.Write(h2, 0, h2.Length);
                    System.Threading.Thread.Sleep(60);

                    int protoCount = 0;
                    while (s2.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt.Type == PacketType.VesselProtoSync)
                        {
                            var v = PacketSerializer.DeserializeVesselProto(pkt.Payload);
                            if (v.VesselId == "rec-1") protoCount++;
                        }
                    }
                    Assert(protoCount == 1, "Reconnect Restores Vessel Once Without Duplicates");
                }
            }
            finally
            {
                srv.Stop();
            }
        }

        private static void TestVesselScienceDataRoundtrip()
        {
            Console.WriteLine("\n--- Testing VesselScienceData Serialization Roundtrip ---");

            Assert(PacketSerializer.ProtocolVersion == 14, "ProtocolVersion bumped to 14");
            Assert((byte)PacketType.VesselScienceData == 29, "PacketType VesselScienceData == 29");
            Assert((byte)PacketType.VesselResourceData == 30, "PacketType VesselResourceData == 30");

            string expNode = "ScienceData\n{\n\tid = crewReport@KerbinSrfLandedShores\n\tdata = 2.5\n\ttransmit = 1\n\ttriggered = True\n\tcontainer = 123\n}";
            string labNode1 = "ScienceData\n{\n\tid = temperatureScan@KerbinFlyingLow\n\tdata = 6.0\n\ttransmit = 0.8\n\ttriggered = True\n\tcontainer = 456\n}";
            string labNode2 = "ScienceData\n{\n\tid = mysteryGoo@KerbinSrfLanded\n\tdata = 10.0\n\ttransmit = 0.5\n\ttriggered = False\n\tcontainer = 457\n}";

            var pkt = new VesselScienceDataPacket
            {
                VesselId = "3f2504e0-4f89-11d3-9a0c-0305e82c3301",
                SourcePlayerId = 7
            };

            var expRec = new ScienceModuleRecord
            {
                PartFlightId = 4294967290u,
                ModuleIndex = 2,
                Kind = ScienceModuleKind.ModuleScienceExperiment,
                ScienceDataNodes = new List<string> { expNode }
            };
            expRec.DataHash = PacketSerializer.ComputeScienceDataHash(expRec.Kind, expRec.ScienceDataNodes);

            var labRec = new ScienceModuleRecord
            {
                PartFlightId = 12345u,
                ModuleIndex = 5,
                Kind = ScienceModuleKind.ModuleScienceLab,
                DataStored = 16.0f,
                StoredScience = 3.75f,
                ScienceDataNodes = new List<string> { labNode1, labNode2 }
            };
            labRec.DataHash = PacketSerializer.ComputeScienceDataHash(labRec.Kind, labRec.ScienceDataNodes, labRec.DataStored, labRec.StoredScience, true);

            pkt.Records.Add(expRec);
            pkt.Records.Add(labRec);

            byte[] framed = PacketSerializer.SerializeVesselScienceData(pkt);
            using (var ms = new MemoryStream(framed))
            {
                NetPacket np = PacketSerializer.ReadFramedPacket(ms);
                Assert(np.Type == PacketType.VesselScienceData, "Framed science packet decodes to VesselScienceData");

                VesselScienceDataPacket dec = PacketSerializer.DeserializeVesselScienceData(np.Payload);
                Assert(dec.VesselId == pkt.VesselId, "VesselScienceData vesselId roundtrip");
                Assert(dec.SourcePlayerId == 7, "VesselScienceData source player id roundtrip");
                Assert(dec.Records.Count == 2, "VesselScienceData record count roundtrip");

                ScienceModuleRecord dExp = dec.Records[0];
                Assert(dExp.PartFlightId == 4294967290u, "Experiment part flightID (uint) roundtrip above int.MaxValue");
                Assert(dExp.ModuleIndex == 2, "Experiment module index roundtrip");
                Assert(dExp.Kind == ScienceModuleKind.ModuleScienceExperiment, "Experiment kind roundtrip");
                Assert(dExp.ScienceDataNodes.Count == 1 && dExp.ScienceDataNodes[0] == expNode, "Experiment ScienceData node text roundtrip");
                Assert(dExp.DataHash == expRec.DataHash, "Experiment data hash stable across roundtrip");

                ScienceModuleRecord dLab = dec.Records[1];
                Assert(dLab.PartFlightId == 12345u && dLab.ModuleIndex == 5, "Lab part/module address roundtrip");
                Assert(dLab.Kind == ScienceModuleKind.ModuleScienceLab, "Lab kind roundtrip");
                Assert(Math.Abs(dLab.DataStored - 16.0f) < 0.001f && Math.Abs(dLab.StoredScience - 3.75f) < 0.001f, "Lab stored science floats roundtrip");
                Assert(dLab.ScienceDataNodes.Count == 2 && dLab.ScienceDataNodes[1] == labNode2, "Lab ScienceData list order preserved");
                Assert(dLab.DataHash == labRec.DataHash, "Lab data hash stable across roundtrip");
            }

            // Empty packet must roundtrip without throwing
            var empty = new VesselScienceDataPacket { VesselId = "empty-vessel", SourcePlayerId = 1 };
            byte[] emptyFramed = PacketSerializer.SerializeVesselScienceData(empty);
            using (var ms = new MemoryStream(emptyFramed))
            {
                NetPacket np = PacketSerializer.ReadFramedPacket(ms);
                VesselScienceDataPacket dec = PacketSerializer.DeserializeVesselScienceData(np.Payload);
                Assert(dec.Records.Count == 0 && dec.VesselId == "empty-vessel", "Empty science packet roundtrip");
            }

            // Hash must change when the science data changes
            var changedRec = new ScienceModuleRecord
            {
                Kind = ScienceModuleKind.ModuleScienceExperiment,
                ScienceDataNodes = new List<string> { expNode, labNode1 }
            };
            string h1 = PacketSerializer.ComputeScienceDataHash(expRec.Kind, expRec.ScienceDataNodes);
            string h2 = PacketSerializer.ComputeScienceDataHash(changedRec.Kind, changedRec.ScienceDataNodes);
            Assert(h1 != h2, "Science data hash changes when data list changes");
        }

        private static void TestVesselScienceDataServerRelayAndLateJoin()
        {
            Console.WriteLine("\n--- Testing VesselScienceData Server Relay, Merge & Late Join ---");

            var server = new CoopServer("127.0.0.1", 0, string.Empty);
            server.Start();
            const string vid = "sci-vessel-1";
            try
            {
                using (var tcp1 = new TcpClient())
                using (var tcp2 = new TcpClient())
                {
                    tcp1.Connect("127.0.0.1", server.BoundPort);
                    tcp2.Connect("127.0.0.1", server.BoundPort);
                    var s1 = tcp1.GetStream();
                    var s2 = tcp2.GetStream();

                    byte[] hs1 = PacketSerializer.SerializeHandshakeRequest("SciPilot1", string.Empty);
                    s1.Write(hs1, 0, hs1.Length);
                    PacketSerializer.ReadFramedPacket(s1); // HandshakeResponse
                    PacketSerializer.ReadFramedPacket(s1); // Career snapshot

                    byte[] hs2 = PacketSerializer.SerializeHandshakeRequest("SciPilot2", string.Empty);
                    s2.Write(hs2, 0, hs2.Length);
                    PacketSerializer.ReadFramedPacket(s2); // HandshakeResponse

                    var expRec = new ScienceModuleRecord
                    {
                        PartFlightId = 777u,
                        ModuleIndex = 1,
                        Kind = ScienceModuleKind.ModuleScienceExperiment,
                        ScienceDataNodes = new List<string> { "ScienceData\n{\n\tid = crewReport@Kerbin\n\tdata = 2\n}" }
                    };
                    expRec.DataHash = PacketSerializer.ComputeScienceDataHash(expRec.Kind, expRec.ScienceDataNodes);

                    var send = new VesselScienceDataPacket { VesselId = vid, SourcePlayerId = 1 };
                    send.Records.Add(expRec);
                    byte[] framed = PacketSerializer.SerializeVesselScienceData(send);
                    s1.Write(framed, 0, framed.Length);

                    bool relayed = false;
                    for (int i = 0; i < 6; i++)
                    {
                        NetPacket pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt != null && pkt.Type == PacketType.VesselScienceData)
                        {
                            var dec = PacketSerializer.DeserializeVesselScienceData(pkt.Payload);
                            if (dec.VesselId == vid && dec.Records.Count == 1 && dec.Records[0].PartFlightId == 777u)
                            {
                                relayed = true;
                                break;
                            }
                        }
                    }
                    Assert(relayed, "Science packet relayed to other authenticated client, not back to sender");

                    // Second changed record for the SAME vessel - server must keep both (merge).
                    var labRec = new ScienceModuleRecord
                    {
                        PartFlightId = 888u,
                        ModuleIndex = 2,
                        Kind = ScienceModuleKind.ModuleScienceLab,
                        DataStored = 5f,
                        StoredScience = 1f,
                        ScienceDataNodes = new List<string> { "ScienceData\n{\n\tid = tempScan@Kerbin\n\tdata = 5\n}" }
                    };
                    labRec.DataHash = PacketSerializer.ComputeScienceDataHash(labRec.Kind, labRec.ScienceDataNodes, labRec.DataStored, labRec.StoredScience, true);
                    var send2 = new VesselScienceDataPacket { VesselId = vid, SourcePlayerId = 1 };
                    send2.Records.Add(labRec);
                    byte[] framed2 = PacketSerializer.SerializeVesselScienceData(send2);
                    s1.Write(framed2, 0, framed2.Length);
                    System.Threading.Thread.Sleep(60);
                    // drain tcp2 relay
                    while (s2.DataAvailable) PacketSerializer.ReadFramedPacket(s2);

                    // Late joiner: new client must receive the merged stored records (both) after handshake.
                    using (var tcp3 = new TcpClient())
                    {
                        tcp3.Connect("127.0.0.1", server.BoundPort);
                        var s3 = tcp3.GetStream();
                        byte[] hs3 = PacketSerializer.SerializeHandshakeRequest("SciLateJoiner", string.Empty);
                        s3.Write(hs3, 0, hs3.Length);
                        System.Threading.Thread.Sleep(80);

                        var parts = new List<uint>();
                        while (s3.DataAvailable)
                        {
                            NetPacket pkt = PacketSerializer.ReadFramedPacket(s3);
                            if (pkt != null && pkt.Type == PacketType.VesselScienceData)
                            {
                                var dec = PacketSerializer.DeserializeVesselScienceData(pkt.Payload);
                                if (dec.VesselId == vid)
                                {
                                    foreach (var r in dec.Records) parts.Add(r.PartFlightId);
                                }
                            }
                        }
                        Assert(parts.Contains(777u) && parts.Contains(888u), "Late joiner receives merged stored science records for vessel");
                    }
                }
            }
            finally
            {
                server.Stop();
            }
        }

        private static void TestVesselResourceDataRoundtrip()
        {
            Console.WriteLine("\n--- Testing VesselResourceData Serialization Roundtrip ---");

            var pkt = new VesselResourceDataPacket
            {
                VesselId = "4a2504e0-4f89-11d3-9a0c-0305e82c3399",
                SourcePlayerId = 4
            };
            pkt.Records.Add(new ResourceAmountRecord
            {
                PartFlightId = 4294967290u,
                ResourceName = "LiquidFuel",
                Amount = 123.456,
                MaxAmount = 500.0,
                DataHash = PacketSerializer.ComputeResourceHash(4294967290u, "LiquidFuel", 123.456, 500.0)
            });
            pkt.Records.Add(new ResourceAmountRecord
            {
                PartFlightId = 42u,
                ResourceName = "ScrapMetal",
                Amount = 0.0,
                MaxAmount = 1000.0,
                DataHash = PacketSerializer.ComputeResourceHash(42u, "ScrapMetal", 0.0, 1000.0)
            });

            byte[] framed = PacketSerializer.SerializeVesselResourceData(pkt);
            using (var ms = new MemoryStream(framed))
            {
                NetPacket np = PacketSerializer.ReadFramedPacket(ms);
                Assert(np.Type == PacketType.VesselResourceData, "Framed resource packet decodes to VesselResourceData");

                VesselResourceDataPacket dec = PacketSerializer.DeserializeVesselResourceData(np.Payload);
                Assert(dec.VesselId == pkt.VesselId && dec.SourcePlayerId == 4, "Resource packet vessel/source roundtrip");
                Assert(dec.Records.Count == 2, "Resource record count roundtrip");
                Assert(dec.Records[0].PartFlightId == 4294967290u, "Resource part flightID (uint) roundtrip above int.MaxValue");
                Assert(dec.Records[0].ResourceName == "LiquidFuel", "Resource name roundtrip");
                Assert(Math.Abs(dec.Records[0].Amount - 123.456) < 0.0001 && Math.Abs(dec.Records[0].MaxAmount - 500.0) < 0.0001, "Resource amount/max roundtrip");
                Assert(dec.Records[0].DataHash == pkt.Records[0].DataHash, "Resource hash stable across roundtrip");
                Assert(dec.Records[1].ResourceName == "ScrapMetal" && dec.Records[1].Amount == 0.0, "Zero-amount mod resource roundtrip");
            }

            // Hash must be deterministic and culture-invariant.
            string hEn, hRu;
            var origCulture = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("en-US");
                hEn = PacketSerializer.ComputeResourceHash(7u, "Oxidizer", 12.34, 90.0);
                System.Threading.Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("ru-RU");
                hRu = PacketSerializer.ComputeResourceHash(7u, "Oxidizer", 12.34, 90.0);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = origCulture;
            }
            Assert(hEn == hRu, "Resource hash identical across locales");

            Assert(PacketSerializer.ComputeResourceHash(1u, "A", 1.0, 10.0) != PacketSerializer.ComputeResourceHash(1u, "A", 2.0, 10.0), "Resource hash changes when amount changes");
            Assert(PacketSerializer.ComputeResourceHash(1u, "A", 1.0, 10.0) != PacketSerializer.ComputeResourceHash(1u, "B", 1.0, 10.0), "Resource hash changes when name changes");
            Assert(PacketSerializer.ComputeResourceHash(1u, "A", 1.0, 10.0) != PacketSerializer.ComputeResourceHash(2u, "A", 1.0, 10.0), "Resource hash changes when part changes");
        }

        private static void TestVesselResourceDataServerRelayLateJoinAndAuthority()
        {
            Console.WriteLine("\n--- Testing VesselResourceData Relay, Merge, Late Join & Authority Rejection ---");

            var server = new CoopServer("127.0.0.1", 0, string.Empty);
            server.Start();
            const string vid = "res-vessel-1";
            try
            {
                using (var tcp1 = new TcpClient())
                using (var tcp2 = new TcpClient())
                {
                    tcp1.Connect("127.0.0.1", server.BoundPort);
                    tcp2.Connect("127.0.0.1", server.BoundPort);
                    var s1 = tcp1.GetStream();
                    var s2 = tcp2.GetStream();

                    byte[] hs1 = PacketSerializer.SerializeHandshakeRequest("ResPilot1", string.Empty);
                    s1.Write(hs1, 0, hs1.Length);
                    PacketSerializer.ReadFramedPacket(s1); // HandshakeResponse
                    PacketSerializer.ReadFramedPacket(s1); // Career snapshot

                    byte[] hs2 = PacketSerializer.SerializeHandshakeRequest("ResPilot2", string.Empty);
                    s2.Write(hs2, 0, hs2.Length);
                    PacketSerializer.ReadFramedPacket(s2);

                    // Pilot1 registers the vessel and becomes its owner (authority).
                    byte[] vp = PacketSerializer.SerializeVesselProto(new VesselProtoPacket { VesselId = vid, VesselName = "ResShip", VesselType = "Ship", ProtoNodeText = "VESSEL {}" });
                    s1.Write(vp, 0, vp.Length);
                    byte[] scene = PacketSerializer.FramePacket(PacketType.PlayerSceneUpdate, bw =>
                    {
                        PacketSerializer.WriteString(bw, "FLIGHT");
                        PacketSerializer.WriteString(bw, vid);
                        PacketSerializer.WriteString(bw, "ResShip");
                    });
                    s1.Write(scene, 0, scene.Length);
                    System.Threading.Thread.Sleep(60);
                    while (s2.DataAvailable) PacketSerializer.ReadFramedPacket(s2);

                    var send = new VesselResourceDataPacket { VesselId = vid, SourcePlayerId = 1 };
                    send.Records.Add(new ResourceAmountRecord { PartFlightId = 111u, ResourceName = "LiquidFuel", Amount = 90.0, MaxAmount = 100.0 });
                    byte[] framed = PacketSerializer.SerializeVesselResourceData(send);
                    s1.Write(framed, 0, framed.Length);

                    bool relayed = false;
                    for (int i = 0; i < 6; i++)
                    {
                        NetPacket pkt = PacketSerializer.ReadFramedPacket(s2);
                        if (pkt != null && pkt.Type == PacketType.VesselResourceData)
                        {
                            var dec = PacketSerializer.DeserializeVesselResourceData(pkt.Payload);
                            if (dec.VesselId == vid && dec.Records.Count == 1 && dec.Records[0].PartFlightId == 111u
                                && dec.Records[0].ResourceName == "LiquidFuel")
                            {
                                relayed = true;
                                break;
                            }
                        }
                    }
                    Assert(relayed, "Resource packet relayed to other authenticated client, not back to sender");

                    // Pilot2 (non-owner) attempts to push a resource update -> must be rejected by authority.
                    var rogue = new VesselResourceDataPacket { VesselId = vid, SourcePlayerId = 2 };
                    rogue.Records.Add(new ResourceAmountRecord { PartFlightId = 111u, ResourceName = "LiquidFuel", Amount = 1.0, MaxAmount = 100.0 });
                    byte[] rogueFramed = PacketSerializer.SerializeVesselResourceData(rogue);
                    while (s1.DataAvailable) PacketSerializer.ReadFramedPacket(s1);
                    s2.Write(rogueFramed, 0, rogueFramed.Length);
                    System.Threading.Thread.Sleep(60);

                    bool rogueReachedOwner = false;
                    bool rogueAmountOnOwner = false;
                    while (s1.DataAvailable)
                    {
                        var pkt = PacketSerializer.ReadFramedPacket(s1);
                        if (pkt != null && pkt.Type == PacketType.VesselResourceData)
                        {
                            rogueReachedOwner = true;
                            var dec = PacketSerializer.DeserializeVesselResourceData(pkt.Payload);
                            if (dec.Records.Count > 0 && dec.Records[0].Amount < 10.0) rogueAmountOnOwner = true;
                        }
                    }
                    Assert(!rogueReachedOwner && !rogueAmountOnOwner, "Non-owner resource update rejected when authority exists");

                    // Owner pushes a second resource (a mod resource on another part) - server must merge.
                    var send2 = new VesselResourceDataPacket { VesselId = vid, SourcePlayerId = 1 };
                    send2.Records.Add(new ResourceAmountRecord { PartFlightId = 222u, ResourceName = "ScrapMetal", Amount = 5.0, MaxAmount = 50.0 });
                    byte[] framed2 = PacketSerializer.SerializeVesselResourceData(send2);
                    s1.Write(framed2, 0, framed2.Length);
                    System.Threading.Thread.Sleep(60);
                    while (s2.DataAvailable) PacketSerializer.ReadFramedPacket(s2);

                    // Late joiner must receive merged records: both LiquidFuel (part 111) and ScrapMetal (part 222).
                    using (var tcp3 = new TcpClient())
                    {
                        tcp3.Connect("127.0.0.1", server.BoundPort);
                        var s3 = tcp3.GetStream();
                        byte[] hs3 = PacketSerializer.SerializeHandshakeRequest("ResLateJoiner", string.Empty);
                        s3.Write(hs3, 0, hs3.Length);
                        System.Threading.Thread.Sleep(80);

                        var partIds = new List<uint>();
                        var names = new List<string>();
                        while (s3.DataAvailable)
                        {
                            NetPacket pkt = PacketSerializer.ReadFramedPacket(s3);
                            if (pkt != null && pkt.Type == PacketType.VesselResourceData)
                            {
                                var dec = PacketSerializer.DeserializeVesselResourceData(pkt.Payload);
                                if (dec.VesselId == vid)
                                {
                                    foreach (var r in dec.Records) { partIds.Add(r.PartFlightId); names.Add(r.ResourceName); }
                                }
                            }
                        }
                        Assert(partIds.Contains(111u) && partIds.Contains(222u), "Late joiner receives merged resource records (all parts) for vessel");
                        Assert(names.Contains("LiquidFuel") && names.Contains("ScrapMetal"), "Late joiner receives multiple resource names");
                    }
                }
            }
            finally
            {
                server.Stop();
            }
        }
    }
}
