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
    int[]? DamStars = null);

internal sealed record OwnChocobo(int Rank, int Pedigree, int Sessions, bool NeedsDressage, bool LearnedDressage, byte AbilityToUnlearn = 0);

internal sealed record BreedingStep(
    BreedingStepKind Kind,
    uint FormId = 0,
    uint MateId = 0,
    int Number = 0,
    bool Female = false,
    DateTime At = default);

internal static class ChocoboBreedingPlan
{
    public const int MaxPedigree = 9;
    public const int MaxRank = 50;
    public const int RetireRank = 40;

    public static int TargetRank(int pedigree) => pedigree >= MaxPedigree ? MaxRank : RetireRank;

    public static List<BreedingStep> GetSteps(OwnChocobo? own, IReadOnlyCollection<BreedingForm> forms, DateTime now) =>
        own != null ? OwnSteps(own) : [FormStep(forms, now)];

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

    private static BreedingStep FormStep(IReadOnlyCollection<BreedingForm> forms, DateTime now)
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

        var mate = forms
            .Where(f => f.Capacity > 0 && f.Female != parent.Female && IsWorthUsing(f, parent.Pedigree))
            .MinBy(f => f.Pedigree);
        return mate != null
            ? new(BreedingStepKind.Cover, parent.ItemId, mate.ItemId, Math.Min(parent.Pedigree + 1, MaxPedigree))
            : new(BreedingStepKind.BuyPermission, parent.ItemId, Number: parent.Pedigree, Female: !parent.Female);
    }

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
               NextStableAction(true, false, false, false) == StableAction.BuyLethe &&
               NextStableAction(true, false, true, false) == StableAction.BuyManual &&
               NextStableAction(true, false, true, true) == StableAction.Unlearn &&
               NextStableAction(false, false, false, false) == StableAction.BuyManual &&
               NextStableAction(false, false, false, true) == StableAction.Teach &&
               NextStableAction(true, true, false, false) == StableAction.Done;
    }
#endif
}
