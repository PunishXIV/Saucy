using Dalamud.Game.ClientState.Conditions;
using ECommons.Throttlers;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Saucy.ChocoboBreeding;

internal static unsafe class RaceChocobo
{
    private const uint DressageType = 14;
    private const uint DressageManual = 9897; // Dressage III
    private const uint LetheWater = 9899;
    private const uint FirstForm = 9561; // Fledgling Chocobo Registration G1-M

    private static readonly InventoryType[] Bags =
        [InventoryType.Inventory1, InventoryType.Inventory2, InventoryType.Inventory3, InventoryType.Inventory4];

    private static List<BreedingForm> forms = [];
    private static ulong requestedFor;

    private static RaceChocoboManager* Manager => RaceChocoboManager.Instance();

    private static Dictionary<uint, RacingChocoboItem> FormRows =>
        field ??= Svc.Data.GetExcelSheet<RacingChocoboItem>()
            .Where(row => row.Item.RowId != 0 && row.Category is >= (byte)FormKind.Proof and <= (byte)FormKind.Permission)
            .ToDictionary(row => row.Item.RowId);

    public static bool IsLoaded => Manager != null && Manager->State == RaceChocoboManager.RaceChocoboState.Loaded;

    public static bool CanRequest => Svc.PlayerState.IsLoaded && !Svc.Condition[ConditionFlag.BoundByDuty56];

    public static (int Rank, int Experience) Progress => IsLoaded ? (Manager->Rank, Manager->ExperienceCurrent) : default;

    public static void RequestOnce()
    {
        if (requestedFor != Svc.PlayerState.ContentId && Manager != null && Manager->State == RaceChocoboManager.RaceChocoboState.Invalid)
        {
            Request();
        }
    }

    public static void Request()
    {
        if (Manager != null && CanRequest)
        {
            requestedFor = Svc.PlayerState.ContentId;
            Manager->RequestParameters();
        }
    }

    public static List<BreedingStep> GetSteps() => ChocoboBreedingPlan.GetSteps(GetOwn(), GetForms(), DateTime.Now);

    public static string Describe(BreedingStep step) => step.Kind switch
    {
        BreedingStepKind.BuyFirstForm => Loc.Format(GamesStrings.BuyXFromTheFeathertrader, ItemName(FirstForm)),
        BreedingStepKind.Register => Loc.Format(GamesStrings.RegisterXWithTheRaceChocoboTrainer, ItemName(step.FormId)),
        BreedingStepKind.Wait => Loc.Format(GamesStrings.YourFledglingIsReadyOnX, FormatDate(step.At)),
        BreedingStepKind.Collect => GamesStrings.CollectYourFledglingFromKatering,
        BreedingStepKind.BuyPermission => Loc.Format(GamesStrings.BuyXFromTheTackAndFeedTraderToBreedWithY,
            ItemName(PermissionId(step.Number, step.Female)), ItemName(step.FormId)),
        BreedingStepKind.Cover => Loc.Format(GamesStrings.TakeXAndYToKateringForAPedigreeZChocobo,
            ItemName(step.FormId), ItemName(step.MateId), step.Number),
        BreedingStepKind.UnlearnAbility => Loc.Format(GamesStrings.HaveTheRaceChocoboTrainerRemoveXWithY,
            AbilityName((byte)step.Number), ItemName(LetheWater)),
        BreedingStepKind.TeachDressage => Loc.Format(GamesStrings.TeachXForMoreRaceEXP, ItemName(DressageManual)),
        BreedingStepKind.Race => Loc.Format(GamesStrings.RaceUntilRankX, step.Number),
        BreedingStepKind.Train => Loc.Format(GamesStrings.UseYourXTrainingSessionsWithGrade3Feed, step.Number),
        BreedingStepKind.Retire => GamesStrings.RetireYourChocoboAtTheRaceChocoboTrainer,
        BreedingStepKind.PraiseDressage => GamesStrings.PraiseDressageWhenYouRetireIt,
        _ => GamesStrings.YourPedigree9ChocoboIsFullyRaised
    };

    public static IReadOnlyList<BreedingForm> GetForms()
    {
        if (EzThrottler.Throttle("Saucy.ChocoboBreeding.Forms", 500))
        {
            forms = ReadForms();
        }

        return forms;
    }

    public static string ItemName(uint itemId) => Svc.Data.GetExcelSheet<Item>().GetRowOrDefault(itemId)?.Name.ToString() ?? itemId.ToString();

    public static string AbilityName(byte ability) =>
        ability != 0 && Svc.Data.GetExcelSheet<ChocoboRaceAbility>().GetRowOrDefault(ability) is { } row ? row.Name.ToString() : "-";

    public static string FormatDate(DateTime date) => date.ToString("g", CultureInfo.CurrentCulture);

    private static OwnChocobo? GetOwn()
    {
        if (!IsLoaded || Manager->Rank == 0)
        {
            return null;
        }

        var learned = Manager->AbilityLearned;
        var learnedDressage = AbilityType(learned) == DressageType;
        var needsDressage = !learnedDressage && AbilityType(Manager->AbilityHereditary) != DressageType;
        return new(Manager->Rank, Manager->GetPedigreeLevel(), Manager->SessionsAvailable, needsDressage, learnedDressage,
            needsDressage ? learned : (byte)0);
    }

    private static uint AbilityType(byte ability) =>
        Svc.Data.GetExcelSheet<ChocoboRaceAbility>().GetRowOrDefault(ability)?.ChocoboRaceAbilityType.RowId ?? 0;

    private static uint PermissionId(int pedigree, bool female) =>
        FormRows.Values.FirstOrDefault(row => row.Category == (byte)FormKind.Permission && IsFemale(row) == female && Pedigree(row) == pedigree).Item.RowId;

    private static bool IsFemale(RacingChocoboItem row) => row.Unknown0 == 1;

    private static int Pedigree(RacingChocoboItem row) => row.Unknown1;

    private static List<BreedingForm> ReadForms()
    {
        var result = new List<BreedingForm>();
        var inventory = InventoryManager.Instance();
        if (inventory == null)
        {
            return result;
        }

        foreach (var bag in Bags)
        {
            var container = inventory->GetInventoryContainer(bag);
            if (container == null || !container->IsLoaded)
            {
                continue;
            }

            for (var i = 0; i < container->Size; i++)
            {
                var slot = container->GetInventorySlot(i);
                if (slot != null && FormRows.TryGetValue(slot->GetBaseItemId(), out var row))
                {
                    result.Add(ReadForm(slot, row));
                }
            }
        }

        return result;
    }

    private static BreedingForm ReadForm(InventoryItem* slot, RacingChocoboItem row)
    {
        var kind = (FormKind)row.Category;
        if (kind == FormKind.Proof)
        {
            var readyAt = DateTimeOffset.FromUnixTimeSeconds(((long)Packed(slot, 0) << 16) | Packed(slot, 1)).LocalDateTime;
            return new(row.Item.RowId, kind, false, 0, 0, ReadyAt: readyAt);
        }

        return new(row.Item.RowId, kind, IsFemale(row), Pedigree(row), kind == FormKind.Fledgling ? 0 : slot->GetCondition(),
            (byte)Packed(slot, 4), SireStars: Stars(Packed(slot, 2)), DamStars: Stars(Packed(slot, 3)));
    }

    private static ushort Packed(InventoryItem* slot, byte index) =>
        (ushort)((slot->GetMateriaId(index) << 4) | (slot->GetMateriaGrade(index) & 0xF));

    private static int[] Stars(ushort packed) => [.. Enumerable.Range(0, 5).Select(i => ((packed >> (i * 2)) & 3) + 1)];
}
