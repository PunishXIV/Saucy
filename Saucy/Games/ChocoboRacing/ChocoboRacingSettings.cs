using System;
using System.Collections.Generic;

namespace Saucy.ChocoboRacing;

public enum ChocoboRaceRoulette : byte
{
    SagoliiRoad = 18,
    CostaDelSol = 19,
    TranquilPaths = 20,
    Random = 21,
    SagoliiRoadNpc = 22,
    CostaDelSolNpc = 23,
    TranquilPathsNpc = 24,
    RandomNpc = 25,
}

[Serializable]
public class ChocoboRacingSettings
{
    public ChocoboRaceRoulette Roulette { get; set; } = ChocoboRaceRoulette.Random;
    public int RaceCount { get; set; } = 1;
    public bool WinsOnly { get; set; }
    public int RankGoal { get; set; }
    public bool RetireAutomatically { get; set; }

    public int PermissionsPerPedigree { get; set; } = 10;
    public bool GatesWhileWaiting { get; set; } = true;
    public bool DiscardLeftoverPermissions { get; set; }
    public bool DiscardOldFormsWhenDone { get; set; }
    public uint NameFirstWord { get; set; }
    public uint NameSecondWord { get; set; }
    public bool TrainRecommendedStats { get; set; }
    public List<int> TrainedStats { get; set; } = [];
    public bool StartedByBreedingRun { get; set; }
    public bool StartedByGateRunner { get; set; }
    public int PingCorrection { get; set; }
    public int CooldownSeconds { get; set; } = 1;
    public bool FreeLane { get; set; } = true;
    public int PreferredLaneMin { get; set; } = 3;
    public int PreferredLaneMax { get; set; } = 4;
    public int FinalSprintPercent { get; set; } = 47;
    public List<uint> ExcludedItems { get; set; } = [];
    public bool UseAbilities { get; set; } = true;
    public List<uint> ExcludedAbilities { get; set; } = [];
    public bool SuperSprintAtStart { get; set; }
    public bool ShowSteeringOverlay { get; set; }
}
