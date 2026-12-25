using Dalamud.Game.ClientState.Conditions;
using ECommons.EzIpcManager;
using ECommons.GameHelpers;
using ECommons.Throttlers;
using Saucy.ChocoboRacing;
using Saucy.IPC;
using Saucy.Resources.Chat;
using Saucy.Resources.Games;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Saucy.ChocoboBreeding;

internal static class BreedingRun
{
    private const int MaxTries = 2;
    private const long RetryAfterMs = 5000;
    private const long StepDelayMs = 500;
    private const long QuestIdleMs = 10000;
    private const int SessionsPerTrip = 10;
    private const int MaxSessionsPerStat = 14;

    private static readonly HashSet<BreedingStepKind> paid = [];
    private static BreedingStep? errand;
    private static int tries;
    private static int permissionsBought;
    private static int raceGoal;
    private static long waitUntil;
    private static bool mayBuyFirstForm;
    private static bool triedGates;
    private static bool triedCleanup;
    private static long questActiveAt;
    private static bool startedByGateRunner;
    private static string lastNotice = string.Empty;

    public static bool IsRunning { get; private set; }

    public static bool IsOwnedByGateRunner => IsRunning && startedByGateRunner;

    public static bool IsBusy => IsRunning && (errand != null || questActiveAt != 0 || PermissionDiscard.IsRunning);

    public static bool IsRetrying => IsRunning && tries > 0;

    public static bool IsStepKnown => RaceChocobo.IsLoaded && RaceChocobo.AreBagsLoaded;

    public static BreedingStep? UpcomingStep => ChocoboBreedingPlan.RunStep(RaceChocobo.GetSteps(), ShouldTrain());

    public static string Status { get; private set; } = string.Empty;

    public static bool CanStart =>
        !IsRunning && MappingTheRealm.IsInstalled && IsStepKnown &&
        (UpcomingStep != null || IsCleanupPending()) &&
        (StableErrand.CanStart || (ChocoboRacingSession.IsActive && UpcomingStep?.Kind == BreedingStepKind.Race));

    public static bool IsCleanupPending() =>
        C.ChocoboRacing.DiscardOldFormsWhenDone && !triedCleanup && IsStepKnown && UpcomingStep == null &&
        ChocoboBreedingPlan.OldForms(RaceChocobo.GetForms()).Length > 0;

    public static bool CanDiscardOldForms =>
        !IsRunning && !PermissionDiscard.IsRunning && IsStepKnown && UpcomingStep == null && !Svc.Condition[ConditionFlag.BoundByDuty56] &&
        !GoldSaucerGameActivity.IsAnyGamePlaying() && ChocoboBreedingPlan.OldForms(RaceChocobo.GetForms()).Length > 0;

    public static void DiscardOldForms() => PermissionDiscard.Start(ChocoboBreedingPlan.OldForms(RaceChocobo.GetForms()));

    public static (int Mgp, int Gil, int Manuals, int Feed) EstimateCosts()
    {
        var first = RaceChocobo.BestPedigree;
        var mgp = 0;
        var gil = first == 0 ? StableErrand.PriceOf(RaceChocobo.FirstForm) : 0;
        var chocobos = 1;
        for (var pedigree = Math.Max(1, first); pedigree < ChocoboBreedingPlan.MaxPedigree; pedigree++)
        {
            mgp += StableErrand.PriceOf(RaceChocobo.PermissionId(pedigree, false)) * Math.Max(1, C.ChocoboRacing.PermissionsPerPedigree);
            gil += RaceChocobo.FeeAt(pedigree);
            chocobos++;
        }

        return (mgp, gil, chocobos * StableErrand.PriceOf(RaceChocobo.DressageManual),
            Math.Min(ChocoboBreedingPlan.MaxRank, RaceChocobo.TrainedStats.Count * MaxSessionsPerStat) * StableErrand.PriceOf(RaceChocobo.FeedId(0)));
    }

    public static void ForgetPayments()
    {
        paid.Clear();
        permissionsBought = 0;
        mayBuyFirstForm = true;
        triedCleanup = false;
        lastNotice = string.Empty;
    }

    public static void Start(bool byGateRunner = false)
    {
        if (!CanStart)
        {
            return;
        }

        raceGoal = 0;
        var isRacing = ChocoboRacingSession.IsActive;
        ChocoboRacingSession.DisableConflictingModules("Breeding", byGateRunner);
        if (isRacing && ChocoboBreedingPlan.RunStep(RaceChocobo.GetSteps()) is { Kind: BreedingStepKind.Race } race)
        {
            raceGoal = race.Number;
            ChocoboRacingSession.ContinueForBreedingRun(raceGoal);
        }
        else if (ChocoboRacingSession.IsEnabled)
        {
            ChocoboRacingSession.SetEnabled(false);
        }

        startedByGateRunner = byGateRunner;
        if (!byGateRunner)
        {
            ForgetPayments();
        }

        errand = null;
        tries = 0;
        waitUntil = 0;
        triedGates = false;
        triedCleanup = false;
        questActiveAt = 0;
        Status = string.Empty;
        IsRunning = true;
        Svc.Log.Information("[ChocoboBreeding] Automatic run started");
    }

    public static void Stop()
    {
        if (!IsRunning)
        {
            return;
        }

        IsRunning = false;
        if (errand != null && StableErrand.Spent > 0)
        {
            MarkPaid(errand);
        }

        errand = null;
        raceGoal = 0;
        PermissionDiscard.Stop();
        StableErrand.Stop();
        if (triedGates)
        {
            GoldSaucerGateRunner.Stop();
        }

        if (C.ChocoboRacing.StartedByBreedingRun)
        {
            ChocoboRacingSession.SetEnabled(false);
        }

        if (questActiveAt != 0 && Questionable.IsQuestingNow())
        {
            Questionable.Stop.TryInvoke("Saucy", out _);
        }

        questActiveAt = 0;
        Svc.Log.Information("[ChocoboBreeding] Automatic run stopped");
    }

    public static void Tick()
    {
        if (!IsRunning)
        {
            if (PermissionDiscard.IsRunning)
            {
                PermissionDiscard.Tick();
            }

            return;
        }

        if (!Svc.ClientState.IsLoggedIn)
        {
            Stop();
            return;
        }

        if (Svc.Condition[ConditionFlag.BoundByDuty56] && !ChocoboRacingSession.IsInRace && !GoldSaucerGateRunner.IsRunning)
        {
            errand = null;
            StableErrand.Stop();
            Status = GamesStrings.PausedWhileYouAreInADuty;
            return;
        }

        if ((TriadRunSession.ModuleEnabled && !GoldSaucerGateRunner.IsInTournament) || (Mahjong.MahjongSession.IsEnabled && !GoldSaucerGateRunner.Owns(ModuleNames.Mahjong)) || C.IsModuleEnabled(ModuleNames.FinerMiner))
        {
            StopWith(ChatStrings.AutomaticBreedingStopped);
            return;
        }

        if (questActiveAt != 0 && !FinishQuest())
        {
            return;
        }

        if (StableErrand.IsRunning)
        {
            Status = Loc.T(StableErrand.Status);
            return;
        }

        if (errand != null)
        {
            FinishErrand(errand);
            return;
        }

        if (PermissionDiscard.IsRunning)
        {
            PermissionDiscard.Tick();
            return;
        }

        if ((raceGoal > 0 && !FinishRacing()) || Environment.TickCount64 < waitUntil || !Player.Interactable || AutoRetainerPause.IsBlocking)
        {
            return;
        }

        waitUntil = Environment.TickCount64 + StepDelayMs;
        NextStep();
    }

    private static void FinishErrand(BreedingStep step)
    {
        errand = null;
        if (StableErrand.Spent > 0)
        {
            MarkPaid(step);
        }

        switch (StableErrand.Result)
        {
            case ErrandResult.Done:
                tries = 0;
                if (step.Kind == BreedingStepKind.Register)
                {
                    paid.Clear();
                    permissionsBought = 0;
                }

                if (step.Kind == BreedingStepKind.Cover && C.ChocoboRacing.DiscardLeftoverPermissions &&
                    RaceChocobo.GetForms().Any(f => f.ItemId == step.MateId && f.Kind == FormKind.Permission && f.Pedigree < step.Number))
                {
                    PermissionDiscard.Start(step.MateId);
                }

                break;
            case ErrandResult.Failed when ++tries < MaxTries:
                waitUntil = Environment.TickCount64 + RetryAfterMs;
                break;
            case ErrandResult.Failed:
                StopAt(step);
                break;
            default:
                StopWith(ChatStrings.AutomaticBreedingStopped);
                break;
        }
    }

    private static bool FinishQuest()
    {
        if (Questionable.IsQuestingNow())
        {
            questActiveAt = Environment.TickCount64;
        }

        if (Questionable.IsQuestingNow() || (!RaceChocobo.CanCover && Environment.TickCount64 - questActiveAt < QuestIdleMs))
        {
            Status = GamesStrings.QuestionableIsDoingTheQuest;
            return false;
        }

        questActiveAt = 0;
        if (!RaceChocobo.CanCover)
        {
            StopWith($"{ChatStrings.AutomaticBreedingStopped} {RaceChocobo.UnlockCoveringText}");
            return false;
        }

        return true;
    }

    private static bool FinishRacing()
    {
        if (ChocoboRacingSession.IsEnabled && C.ChocoboRacing.StartedByBreedingRun)
        {
            if (!ChocoboRacingSession.IsActive && IsStepKnown && UpcomingStep?.Kind == BreedingStepKind.Train)
            {
                ChocoboRacingSession.SetEnabled(false);
                raceGoal = 0;
                return true;
            }

            Status = $"{Loc.Format(GamesStrings.RaceUntilRankX, raceGoal)}: {Loc.T(ChocoboRacingSession.Status)}";
            return false;
        }

        if (!RaceChocobo.IsLoaded)
        {
            RaceChocobo.RequestIfMissing();
            return false;
        }

        var reached = RaceChocobo.Progress.Rank >= raceGoal;
        raceGoal = 0;
        if (!reached)
        {
            StopWith(ChatStrings.AutomaticBreedingStopped);
        }

        return reached;
    }

    private static void NextStep()
    {
        if (!RaceChocobo.IsLoaded || !RaceChocobo.AreBagsLoaded)
        {
            if (EzThrottler.Throttle("Saucy.BreedingRun.Request", 5000))
            {
                RaceChocobo.Request();
            }

            return;
        }

        var step = UpcomingStep;
        if (step == null)
        {
            if (IsCleanupPending())
            {
                triedCleanup = true;
                DiscardOldForms();
                return;
            }

            StopWith(ChatStrings.AutomaticBreedingDone, isError: false);
            return;
        }

        mayBuyFirstForm &= step.Kind == BreedingStepKind.BuyFirstForm;
        Status = RaceChocobo.Describe(step);
        if (step.Kind == BreedingStepKind.Wait)
        {
            if (!startedByGateRunner)
            {
                Wait(step);
            }

            return;
        }

        if (GoldSaucerGateRunner.IsRunning && !startedByGateRunner)
        {
            if (!GoldSaucerGateRunner.IsAtGate && !GoldSaucerGateRunner.IsInDutyActivity)
            {
                GoldSaucerGateRunner.Stop();
            }

            return;
        }

        if (GoldSaucerGameActivity.IsAnyGamePlaying())
        {
            return;
        }

        triedGates = false;
        if (step.Kind == BreedingStepKind.Race)
        {
            raceGoal = step.Number;
            ChocoboRacingSession.SetEnabled(true, raceGoal, startedByBreedingRun: true);
            return;
        }

        if (step.Kind == BreedingStepKind.UnlockCovering && RaceChocobo.TryStartCoveringQuest())
        {
            questActiveAt = Environment.TickCount64;
            return;
        }

        if (step.Kind == BreedingStepKind.BuyFirstForm && !mayBuyFirstForm)
        {
            StopWith(ChatStrings.AutomaticBreedingStoppedFormMissing);
            return;
        }

        if (!StableErrand.TryGetCost(step, out var cost) || (cost > 0 && IsPaid(step)) || !StableErrand.CanAfford(step, cost))
        {
            StopAt(step);
            return;
        }

        if (StableErrand.CanStart)
        {
            if (step.Kind == BreedingStepKind.Cover)
            {
                LogCoverChoice(step);
            }

            errand = step;
            StableErrand.Start(step, retire: true);
        }
    }

    private static bool ShouldTrain()
    {
        var sessions = RaceChocobo.TrainingPlan.Sum();
        if (sessions > 0 && RaceChocobo.Progress.Rank >= ChocoboBreedingPlan.MaxRank)
        {
            return true;
        }

        var step = new BreedingStep(BreedingStepKind.Train);
        return sessions >= SessionsPerTrip && StableErrand.TryGetCost(step, out var cost) && StableErrand.CanAfford(step, cost);
    }

    private static void Wait(BreedingStep step)
    {
        if (triedGates || GoldSaucerGameActivity.IsAnyGamePlaying() || !StableErrand.CanStart)
        {
            return;
        }

        if (!StableErrand.IsAtTrainer)
        {
            errand = step;
            StableErrand.GoToTrainer(step);
            return;
        }

        if (!C.ChocoboRacing.GatesWhileWaiting)
        {
            return;
        }

        triedGates = true;
        GoldSaucerGateRunner.Start();
    }

    // Both buy the same manual, so together they may pay once per chocobo.
    private static BreedingStepKind PaymentFor(BreedingStep step) =>
        step.Kind == BreedingStepKind.UnlearnAbility ? BreedingStepKind.TeachDressage : step.Kind;

    private static void LogCoverChoice(BreedingStep step)
    {
        var forms = RaceChocobo.GetForms();
        var parent = forms.FirstOrDefault(f => f.ItemId == step.FormId);
        static string Stars(BreedingForm f) => $"sire {string.Join("", f.SireStars ?? [])} dam {string.Join("", f.DamStars ?? [])}";
        var mates = forms.Where(f => f.ItemId == step.MateId).Select(f =>
            $"{(f.SlotKey == step.MateSlot ? "*" : "")}{f.SlotKey:X} {Stars(f)} score {(parent == null ? 0 : ChocoboBreedingPlan.GeneScore(parent, f)):0.##}");
        Svc.Log.Information($"[ChocoboBreeding] Cover {RaceChocobo.ItemName(step.FormId)} ({(parent == null ? "?" : Stars(parent))}) with {RaceChocobo.ItemName(step.MateId)} slot {step.MateSlot:X}; candidates: {string.Join("; ", mates)}");
    }

    private static void MarkPaid(BreedingStep step)
    {
        paid.Add(PaymentFor(step));
        if (step.Kind == BreedingStepKind.BuyPermission)
        {
            permissionsBought++;
        }
    }

    // The plan buys several permissions per pedigree to compare, so one purchase must not block the next.
    private static bool IsPaid(BreedingStep step) => step.Kind switch
    {
        BreedingStepKind.Train => false,
        BreedingStepKind.BuyPermission => permissionsBought >= Math.Max(1, C.ChocoboRacing.PermissionsPerPedigree),
        _ => paid.Contains(PaymentFor(step)),
    };

    private static void StopAt(BreedingStep step) =>
        StopWith(Loc.Format(ChatStrings.AutomaticBreedingStoppedAtX, RaceChocobo.Describe(step)));

    private static void StopWith(string message, bool isError = true)
    {
        Stop();
        if (startedByGateRunner && message == lastNotice)
        {
            return;
        }

        lastNotice = message;
        if (isError)
        {
            Svc.Chat.PrintError(message);
        }
        else
        {
            Svc.Chat.Print(message);
        }

        if (C.PlaySound && !startedByGateRunner)
        {
            P.PlaySound();
        }
    }
}
