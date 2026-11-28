using System;
using System.Collections.Generic;

namespace KSPCoop.Shared
{
    public enum WarpVoteStatus : byte
    {
        None = 0,
        Voting = 1,
        Approved = 2,
        Rejected = 3
    }

    [Serializable]
    public class WarpStatePacket
    {
        public double ServerUtc;
        public int CurrentWarpIndex;   // Index into KSP TimeWarp.warpRates (0 = 1x)
        public float CurrentWarpRate;  // e.g., 1, 5, 10, 50, 100, 1000, 10000, 100000
        public bool IsPhysicsWarp;
        public int ProposedWarpIndex;
        public bool ProposedIsPhysicsWarp;
        public int ProposerPlayerId;
        public WarpVoteStatus VoteStatus;
        public int VotesFor;
        public int VotesRequired;
    }

    /// <summary>
    /// Manages warp consensus between players.
    /// - Speeding up (targetRate > currentRate) requires unanimous agreement of all connected players.
    /// - Slowing down or dropping to 1x (emergency drop / atmosphere entry / maneuver node) is immediate without a vote.
    /// </summary>
    public class WarpConsensusManager
    {
        public static readonly float[] StandardWarpRates = { 1f, 5f, 10f, 50f, 100f, 1000f, 10000f, 100000f };
        public static readonly float[] PhysicsWarpRates = { 1f, 2f, 3f, 4f };

        public int CurrentWarpIndex { get; private set; }
        public bool IsPhysicsWarp { get; private set; }
        public int ProposedWarpIndex { get; private set; }
        public bool ProposedIsPhysicsWarp { get; private set; }
        public int ProposerPlayerId { get; private set; }
        public WarpVoteStatus Status { get; private set; } = WarpVoteStatus.None;

        private readonly Dictionary<int, bool> _votes = new Dictionary<int, bool>();

        public static float GetRate(int index, bool isPhysics)
        {
            float[] rates = isPhysics ? PhysicsWarpRates : StandardWarpRates;
            int idx = Math.Max(0, Math.Min(index, rates.Length - 1));
            return rates[idx];
        }

        public float CurrentWarpRate => GetRate(CurrentWarpIndex, IsPhysicsWarp);

        public WarpStatePacket ProposeWarp(int playerId, int targetWarpIndex, bool isPhysicsWarp, ICollection<int> connectedPlayerIds)
        {
            float[] rates = isPhysicsWarp ? PhysicsWarpRates : StandardWarpRates;
            targetWarpIndex = Math.Max(0, Math.Min(targetWarpIndex, rates.Length - 1));
            float targetRate = rates[targetWarpIndex];

            // Instant warp-down safety override: any player can slow down or drop to 1x immediately
            if (targetWarpIndex == 0 || targetRate <= CurrentWarpRate)
            {
                CurrentWarpIndex = targetWarpIndex;
                IsPhysicsWarp = isPhysicsWarp;
                ProposedWarpIndex = targetWarpIndex;
                ProposedIsPhysicsWarp = isPhysicsWarp;
                ProposerPlayerId = playerId;
                Status = WarpVoteStatus.Approved;
                _votes.Clear();
                return BuildPacket(0, connectedPlayerIds.Count);
            }

            // Single-player in session: approve immediately
            if (connectedPlayerIds.Count <= 1)
            {
                CurrentWarpIndex = targetWarpIndex;
                IsPhysicsWarp = isPhysicsWarp;
                ProposedWarpIndex = targetWarpIndex;
                ProposedIsPhysicsWarp = isPhysicsWarp;
                ProposerPlayerId = playerId;
                Status = WarpVoteStatus.Approved;
                _votes.Clear();
                return BuildPacket(0, 1, 1);
            }

            // Multi-player warp-up requires consensus; do NOT mutate CurrentWarpIndex/IsPhysicsWarp until approved!
            ProposedWarpIndex = targetWarpIndex;
            ProposedIsPhysicsWarp = isPhysicsWarp;
            ProposerPlayerId = playerId;
            Status = WarpVoteStatus.Voting;
            _votes.Clear();
            _votes[playerId] = true; // Proposer automatically votes Yes

            return EvaluateVotes(0, connectedPlayerIds);
        }

        public WarpStatePacket CastVote(int playerId, bool approve, ICollection<int> connectedPlayerIds)
        {
            if (Status != WarpVoteStatus.Voting)
                return BuildPacket(0, connectedPlayerIds.Count);

            if (!approve)
            {
                Status = WarpVoteStatus.Rejected;
                _votes.Clear();
                return BuildPacket(0, connectedPlayerIds.Count);
            }

            _votes[playerId] = true;
            return EvaluateVotes(0, connectedPlayerIds);
        }

        public WarpStatePacket OnPlayerDisconnected(int playerId, ICollection<int> remainingPlayerIds)
        {
            _votes.Remove(playerId);
            if (Status == WarpVoteStatus.Voting)
            {
                if (remainingPlayerIds.Count == 0)
                {
                    Status = WarpVoteStatus.None;
                    CurrentWarpIndex = 0;
                    IsPhysicsWarp = false;
                    return BuildPacket(0, 0);
                }
                return EvaluateVotes(0, remainingPlayerIds);
            }
            return BuildPacket(0, remainingPlayerIds.Count);
        }

        private WarpStatePacket EvaluateVotes(double serverUtc, ICollection<int> connectedPlayerIds)
        {
            int yesCount = 0;
            foreach (int pid in connectedPlayerIds)
            {
                bool voted;
                if (_votes.TryGetValue(pid, out voted) && voted)
                    yesCount++;
            }

            if (yesCount >= connectedPlayerIds.Count && connectedPlayerIds.Count > 0)
            {
                CurrentWarpIndex = ProposedWarpIndex;
                IsPhysicsWarp = ProposedIsPhysicsWarp;
                Status = WarpVoteStatus.Approved;
                _votes.Clear();
            }

            return BuildPacket(serverUtc, connectedPlayerIds.Count, yesCount);
        }

        public WarpStatePacket BuildPacket(double serverUtc, int totalPlayers, int votesFor = 0)
        {
            return new WarpStatePacket
            {
                ServerUtc = serverUtc,
                CurrentWarpIndex = CurrentWarpIndex,
                CurrentWarpRate = CurrentWarpRate,
                IsPhysicsWarp = IsPhysicsWarp,
                ProposedWarpIndex = ProposedWarpIndex,
                ProposedIsPhysicsWarp = ProposedIsPhysicsWarp,
                ProposerPlayerId = ProposerPlayerId,
                VoteStatus = Status,
                VotesFor = votesFor > 0 ? votesFor : _votes.Count,
                VotesRequired = totalPlayers
            };
        }
    }
}
