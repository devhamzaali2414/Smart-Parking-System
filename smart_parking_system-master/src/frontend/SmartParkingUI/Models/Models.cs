using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace SmartParkingUI.Models
{
    public sealed class SimulateArrivalResponse
    {
        [JsonPropertyName("chosen_slot")]
        public int[]? ChosenSlot { get; set; }

        [JsonPropertyName("path")]
        public List<int[]>? Path { get; set; }

        [JsonPropertyName("explainability")]
        public Explainability? Explainability { get; set; }

        [JsonPropertyName("metrics")]
        public Dictionary<string, object?>? Metrics { get; set; }
    }

    public sealed class Explainability
    {
        // backend sends final_decision
        [JsonPropertyName("final_decision")]
        public string? FinalDecision { get; set; }

        [JsonPropertyName("a_star")]
        public AStarInfo? AStar { get; set; }

        [JsonPropertyName("fuzzy")]
        public FuzzyInfo? Fuzzy { get; set; }

        [JsonPropertyName("rl")]
        public RlInfo? Rl { get; set; }

        [JsonPropertyName("ml")]
        public MlInfo? Ml { get; set; }
    }

    public sealed class AStarInfo
    {
        [JsonPropertyName("path_length")]
        public int? PathLength { get; set; }

        [JsonPropertyName("nodes_expanded")]
        public int? NodesExpanded { get; set; }
    }

    public sealed class FuzzyInfo
    {
        [JsonPropertyName("members")]
        public Dictionary<string, double>? Members { get; set; }

        [JsonPropertyName("score")]
        public double? Score { get; set; }
    }

    public sealed class RlInfo
    {
        [JsonPropertyName("top_actions")]
        public List<RlAction>? TopActions { get; set; }
    }

    public sealed class RlAction
    {
        [JsonPropertyName("slot")]
        public int[] Slot { get; set; } = new[] { -1, -1 };

        [JsonPropertyName("q")]
        public double Q { get; set; }
    }

    public sealed class MlInfo
    {
        [JsonPropertyName("model_loaded")]
        public bool ModelLoaded { get; set; }

        [JsonPropertyName("status")]
        public string? Status { get; set; }

        [JsonPropertyName("top_slots")]
        public List<MlSlot>? TopSlots { get; set; }
    }

    public sealed class MlSlot
    {
        [JsonPropertyName("slot")]
        public int[] Slot { get; set; } = new[] { -1, -1 };

        [JsonPropertyName("p_good")]
        public double PGood { get; set; }
    }
}
