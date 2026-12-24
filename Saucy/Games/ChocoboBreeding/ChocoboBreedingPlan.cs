using System;
using System.Collections.Generic;
using System.Linq;

namespace Saucy.ChocoboBreeding;

internal enum FormKind : byte
{
    Proof = 1,
    Fledgling = 2,
    Retired = 3,
    Permission = 4,
}

internal enum BreedingStepKind
{
    BuyFirstForm,
    Register,
    Wait,
    Collect,
    UnlockCovering,
    BuyPermission,
    Cover,
    UnlearnAbility,
    TeachDressage,
    Race,
    Train,
    Retire,
    PraiseDressage,
    Done,
}

internal enum StableAction
{
    Done,
    BuyLethe,
    BuyManual,
    BuyPermission,
    Unlearn,
    Teach,
    OpenRetiring,
    Cover,
    Collect,
    BuyForm,
    Register,
    Retire,
    GoToTrainer,
    BuyFeed,
    Train,
}

internal sealed record BreedingForm(
    uint ItemId,
    FormKind Kind,
    bool Female,
    int Pedigree,
    int Capacity,
    byte Ability = 0,
    DateTime ReadyAt = default,
    int[]? SireStars = null,
    int[]? DamStars = null,
    uint SlotKey = 0);

internal sealed record OwnChocobo(int Rank, int Pedigree, int Sessions, bool NeedsDressage, bool LearnedDressage, byte AbilityToUnlearn = 0);

internal sealed record BreedingStep(
    BreedingStepKind Kind,
    uint FormId = 0,
    uint MateId = 0,
    int Number = 0,
    bool Female = false,
    DateTime At = default,
    uint MateSlot = 0);

internal static class ChocoboBreedingPlan
{
    public const int MaxPedigree = 9;
    public const int MaxRank = 50;
    public const int RetireRank = 40;
    private const int FullStat = 100;
    private const int PointsPerSession = 3;
    private const int MaxStars = 4;

    public static int TargetRank(int pedigree) => pedigree >= MaxPedigree ? MaxRank : RetireRank;

    public static List<BreedingStep> GetSteps(OwnChocobo? own, IReadOnlyCollection<BreedingForm> forms, DateTime now, bool canCover = true, int permissionsPerPedigree = 1)
    {
        if (own != null)
        {
            return OwnSteps(own);
        }

        var step = FormStep(forms, now, Math.Max(1, permissionsPerPedigree));
        return [!canCover && step.Kind is (BreedingStepKind.BuyPermission or BreedingStepKind.Cover) ? new(BreedingStepKind.UnlockCovering) : step];
    }

    public static BreedingStep? RunStep(IEnumerable<BreedingStep> steps, bool train = false) =>
        steps.FirstOrDefault(step => step.Kind is not (BreedingStepKind.PraiseDressage or BreedingStepKind.Done) && (train || step.Kind != BreedingStepKind.Train));

    public static int NextTrainedStat(IReadOnlyList<int> percents, IEnumerable<int> stats) =>
        stats.Where(stat => percents[stat] < FullStat).OrderBy(stat => percents[stat]).ThenBy(stat => stat).FirstOrDefault(-1);

    public static int[] PlanTraining(IReadOnlyList<int> percents, IReadOnlyCollection<int> stats, int sessions)
    {
        var trained = percents.ToArray();
        var counts = new int[trained.Length];
        for (; sessions > 0 && NextTrainedStat(trained, stats) is >= 0 and var stat; sessions--)
        {
            counts[stat]++;
            trained[stat] += PointsPerSession;
        }

        return counts;
    }

    public static StableAction NextStableAction(bool slotTaken, bool hasDressage, bool hasLethe, bool hasManual) =>
        hasDressage ? StableAction.Done
        : slotTaken && !hasLethe ? StableAction.BuyLethe
        : !hasManual ? StableAction.BuyManual
        : slotTaken ? StableAction.Unlearn
        : StableAction.Teach;

    private static List<BreedingStep> OwnSteps(OwnChocobo own)
    {
        var steps = new List<BreedingStep>();
        var target = TargetRank(own.Pedigree);
        if (own.Pedigree >= MaxPedigree)
        {
            if (own.Sessions > 0)
            {
                steps.Add(new(BreedingStepKind.Train, Number: own.Sessions));
            }
        }
        else if (own.Rank >= target)
        {
            steps.Add(new(BreedingStepKind.Retire));
            if (own.LearnedDressage)
            {
                steps.Add(new(BreedingStepKind.PraiseDressage));
            }

            return steps;
        }
        else if (own.NeedsDressage)
        {
            if (own.AbilityToUnlearn != 0)
            {
                steps.Add(new(BreedingStepKind.UnlearnAbility, Number: own.AbilityToUnlearn));
            }

            steps.Add(new(BreedingStepKind.TeachDressage));
        }

        if (own.Rank < target)
        {
            steps.Add(new(BreedingStepKind.Race, Number: target));
        }

        if (steps.Count == 0)
        {
            steps.Add(new(BreedingStepKind.Done));
        }

        return steps;
    }

    private static BreedingStep FormStep(IReadOnlyCollection<BreedingForm> forms, DateTime now, int permissionsPerPedigree)
    {
        if (forms.FirstOrDefault(f => f.Kind == FormKind.Proof) is { } proof)
        {
            return now >= proof.ReadyAt
                ? new(BreedingStepKind.Collect, proof.ItemId)
                : new(BreedingStepKind.Wait, proof.ItemId, At: proof.ReadyAt);
        }

        var fledgling = forms.Where(f => f.Kind == FormKind.Fledgling).MaxBy(f => f.Pedigree);
        var parent = forms.Where(f => f.Kind == FormKind.Retired && f.Capacity > 0).MaxBy(f => f.Pedigree);
        if (fledgling != null && (parent == null || fledgling.Pedigree > parent.Pedigree))
        {
            return new(BreedingStepKind.Register, fledgling.ItemId);
        }

        if (parent == null)
        {
            return new(BreedingStepKind.BuyFirstForm);
        }

        // One random permission per pedigree left most genes weak; players roll several and keep the best.
        var mates = forms.Where(f => f.Capacity > 0 && f.Female != parent.Female && IsWorthUsing(f, parent.Pedigree)).ToList();
        if (mates.Count(f => f.Kind == FormKind.Permission) < permissionsPerPedigree && !mates.Exists(f => f.Kind == FormKind.Retired))
        {
            return new(BreedingStepKind.BuyPermission, parent.ItemId, Number: parent.Pedigree, Female: !parent.Female);
        }

        var mate = mates.OrderByDescending(f => GeneScore(parent, f)).ThenBy(f => f.Pedigree).First();
        return new(BreedingStepKind.Cover, parent.ItemId, mate.ItemId, Math.Min(parent.Pedigree + 1, MaxPedigree), MateSlot: mate.SlotKey);
    }

    // Foals take one random gene per stat from each parent; full stars on both sides lock a stat in.
    internal static double GeneScore(BreedingForm parent, BreedingForm mate)
    {
        if (mate.SireStars is not { } sire || mate.DamStars is not { } dam)
        {
            return 0;
        }

        var score = 0.0;
        for (var stat = 0; stat < sire.Length && stat < dam.Length; stat++)
        {
            var mateFull = ((sire[stat] == MaxStars ? 1 : 0) + (dam[stat] == MaxStars ? 1 : 0)) / 2.0;
            var parentFull = parent.SireStars is { } ps && parent.DamStars is { } pd
                ? ((ps[stat] == MaxStars ? 1 : 0) + (pd[stat] == MaxStars ? 1 : 0)) / 2.0
                : 0;
            score += ((sire[stat] + dam[stat]) / 2.0) + (parentFull * mateFull);
        }

        return score;
    }

    // Only once a pedigree 9 chocobo is raised: a lower retired form can still be the only parent before that.
    public static uint[] OldForms(IEnumerable<BreedingForm> forms) =>
        [.. forms.Where(f => f.Kind is FormKind.Retired or FormKind.Permission && f.Pedigree < MaxPedigree).Select(f => f.ItemId).Distinct()];

    private static bool IsWorthUsing(BreedingForm mate, int pedigree) => mate.Kind switch
    {
        FormKind.Retired => mate.Pedigree >= pedigree,
        FormKind.Permission => mate.Pedigree == pedigree || (pedigree == MaxPedigree - 1 && mate.Pedigree == MaxPedigree),
        _ => false
    };

#if DEBUG
    public static bool SelfCheck()
    {
        var now = new DateTime(2026, 1, 10);
        BreedingForm Retired(int pedigree, bool female, int capacity = 1) => new(1, FormKind.Retired, female, pedigree, capacity);
        BreedingForm Permission(int pedigree, bool female) => new(2, FormKind.Permission, female, pedigree, 1);
        BreedingForm Stars(uint slot, int[] sire, int[] dam) => new(2, FormKind.Permission, true, 2, 1, SireStars: sire, DamStars: dam, SlotKey: slot);
        BreedingForm Fledgling(int pedigree) => new(3, FormKind.Fledgling, false, pedigree, 0);
        BreedingForm Proof(int day) => new(4, FormKind.Proof, false, 0, 0, ReadyAt: new(2026, 1, day));
        string Own(int rank, int pedigree, int sessions = 0, bool teach = false, bool learned = false, byte unlearn = 0) =>
            string.Join(',', GetSteps(new(rank, pedigree, sessions, teach, learned, unlearn), [], now).Select(s => $"{s.Kind}{s.Number}"));
        string Bags(params BreedingForm[] forms) =>
            string.Join(',', GetSteps(null, forms, now).Select(s => $"{s.Kind}{s.Number}{(s.Female ? "F" : "")}"));

        return Own(5, 1, teach: true) == "TeachDressage0,Race40" &&
               Own(5, 1) == "Race40" &&
               Own(11, 1, teach: true, unlearn: 65) == "UnlearnAbility65,TeachDressage0,Race40" &&
               Own(40, 1, teach: true, unlearn: 65) == "Retire0" &&
               Own(39, 8) == "Race40" &&
               Own(40, 1, teach: true) == "Retire0" &&
               Own(45, 1, learned: true) == "Retire0,PraiseDressage0" &&
               Own(40, 9, sessions: 2) == "Train2,Race50" &&
               Own(50, 9) == "Done0" &&
               Bags() == "BuyFirstForm0" &&
               GetSteps(null, [Retired(2, false), Permission(2, true)], now, permissionsPerPedigree: 3)[0].Kind == BreedingStepKind.BuyPermission &&
               GetSteps(null, [Retired(2, false), Stars(10, [1, 1, 1, 1, 1], [2, 2, 2, 2, 2]), Stars(11, [4, 4, 4, 4, 4], [3, 3, 3, 3, 3]),
                   Stars(12, [2, 2, 2, 2, 2], [2, 2, 2, 2, 2])], now, permissionsPerPedigree: 3)[0] is { Kind: BreedingStepKind.Cover, MateSlot: 11 } &&
               GetSteps(null, [Retired(2, false), Retired(2, true), Permission(2, true)], now, permissionsPerPedigree: 3)[0].Kind == BreedingStepKind.Cover &&
               Bags(Fledgling(1)) == "Register0" &&
               Bags(Fledgling(1), Retired(3, true)) == "BuyPermission3" &&
               Bags(Fledgling(4), Retired(3, true)) == "Register0" &&
               Bags(Proof(11), Fledgling(1)) == "Wait0" &&
               Bags(Proof(10)) == "Collect0" &&
               Bags(Retired(2, false)) == "BuyPermission2F" &&
               Bags(Retired(2, false), Permission(1, true)) == "BuyPermission2F" &&
               Bags(Retired(2, false), Permission(2, false)) == "BuyPermission2F" &&
               Bags(Retired(2, false), Permission(2, true)) == "Cover3" &&
               Bags(Retired(9, false), Permission(9, true)) == "Cover9" &&
               Bags(Retired(1, false), Permission(9, true), Permission(9, false)) == "BuyPermission1F" &&
               Bags(Retired(1, false), Permission(9, true), Permission(1, true)) == "Cover2" &&
               Bags(Retired(8, false), Permission(9, true)) == "Cover9" &&
               Bags(Retired(1, false), Retired(5, true)) == "BuyPermission5" &&
               Bags(Retired(2, false, 0)) == "BuyFirstForm0" &&
               Bags(Permission(5, true)) == "BuyFirstForm0" &&
               GetSteps(null, [Retired(1, false), Permission(1, true)], now, canCover: false)[0].Kind == BreedingStepKind.UnlockCovering &&
               GetSteps(null, [Retired(1, false), Permission(1, true)], now)[0].Kind == BreedingStepKind.Cover &&
               GetSteps(null, [Retired(1, false)], now, canCover: false)[0].Kind == BreedingStepKind.UnlockCovering &&
               GetSteps(null, [Fledgling(1)], now, canCover: false)[0].Kind == BreedingStepKind.Register &&
               RunStep(GetSteps(new(40, 9, 2, false, false), [], now)) is { Kind: BreedingStepKind.Race, Number: 50 } &&
               RunStep(GetSteps(new(50, 9, 2, false, false), [], now)) == null &&
               RunStep(GetSteps(new(50, 9, 0, false, false), [], now)) == null &&
               RunStep(GetSteps(new(45, 1, 0, false, true), [], now)) is { Kind: BreedingStepKind.Retire } &&
               RunStep(GetSteps(new(50, 9, 2, false, false), [], now), train: true) is { Kind: BreedingStepKind.Train, Number: 2 } &&
               PlanTraining([60, 60, 60, 60, 60], [2, 3], 50).SequenceEqual([0, 0, 14, 14, 0]) &&
               PlanTraining([60, 60, 60, 60, 60], [0, 1, 2, 3, 4], 7).SequenceEqual([2, 2, 1, 1, 1]) &&
               PlanTraining([60, 60, 99, 60, 60], [2], 5).SequenceEqual([0, 0, 1, 0, 0]) &&
               PlanTraining([60, 60, 60, 60, 60], [], 50).Sum() == 0 &&
               NextTrainedStat([70, 60, 60, 100, 60], [0, 3]) == 0 &&
               OldForms([new(11, FormKind.Retired, true, 8, 0), new(11, FormKind.Retired, true, 8, 9), new(12, FormKind.Permission, true, 1, 1),
                   new(13, FormKind.Retired, true, 9, 1), new(14, FormKind.Permission, true, 9, 1), new(15, FormKind.Fledgling, true, 1, 0),
                   new(16, FormKind.Proof, true, 0, 0)]).SequenceEqual([11u, 12u]) &&
               NextStableAction(true, false, false, false) == StableAction.BuyLethe &&
               NextStableAction(true, false, true, false) == StableAction.BuyManual &&
               NextStableAction(true, false, true, true) == StableAction.Unlearn &&
               NextStableAction(false, false, false, false) == StableAction.BuyManual &&
               NextStableAction(false, false, false, true) == StableAction.Teach &&
               NextStableAction(true, true, false, false) == StableAction.Done;
    }
#endif
}
