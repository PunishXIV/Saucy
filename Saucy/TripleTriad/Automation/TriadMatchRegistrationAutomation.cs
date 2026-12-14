using ECommons.Automation.UIInput;
using ECommons.Throttlers;
using ECommons.UIHelpers.AddonMasterImplementations;
using Saucy.Framework;
using System;
using static ECommons.GenericHelpers;

namespace Saucy.TripleTriad;

internal static unsafe class TriadMatchRegistrationAutomation
{
    private const int MatchAcceptRetryCooldownFrames = 15;
    private const string DismissThrottleKey = "TriadRequestQuit";

    private const string MatchingWindowName = "LovmConfirm"; // Shared by Lord of Verminion (1) and Triple Triad (2)
    private const int MatchingGameTriad = 2;
    private const uint MatchingRegisterButtonId = 35;

    private static int framesSinceMatchAcceptAttempt;

    public static void ResetSession() => framesSinceMatchAcceptAttempt = 0;

    public static void Tick()
    {
        TriadRewardDropTracker.ResetSnapshot();
        TryAccept();
    }

    public static void TickMatching()
    {
        if (TriadOpenTournament.TryGetReadyWindow(MatchingWindowName, out var window) &&
            window->AtkValuesCount > 0 && window->AtkValues[0].Int == MatchingGameTriad &&
            EzThrottler.Throttle("Saucy.TriadMatching", 1000) &&
            AddonButton.TryClick(window, MatchingRegisterButtonId))
        {
            Svc.Log.Info("[TriadMatching] Opponent found, registering for the match.");
        }
    }

    public static bool TryDismiss()
    {
        if (!TriadLocalClientStructs.TryGetRequest(out var request))
        {
            return true;
        }

        var addon = &request->AtkUnitBase;

        if (!EzThrottler.Throttle(DismissThrottleKey))
        {
            return false;
        }

        try
        {
            addon->FireCallbackInt(1);
            addon->Update(0);
            if (!addon->IsVisible)
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, "[TriadMatchRegistrationAutomation] Request FireCallbackInt(1) failed");
        }

        try
        {
            new AddonMaster.TripleTriadRequest(addon).Quit();
            addon->Update(0);
            if (!addon->IsVisible)
            {
                return true;
            }
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, "[TriadMatchRegistrationAutomation] AddonMaster Quit failed");
        }

        try
        {
            addon->Close(true);
            addon->Update(0);
        }
        catch (Exception ex)
        {
            Svc.Log.Verbose(ex, "[TriadMatchRegistrationAutomation] Registration Close(true) failed");
        }

        return !addon->IsVisible;
    }

    private static void TryAccept()
    {
        try
        {
            if (!TriadLocalClientStructs.TryGetRequest(out var request))
            {
                framesSinceMatchAcceptAttempt = 0;
                return;
            }

            var addon = &request->AtkUnitBase;

            if (framesSinceMatchAcceptAttempt > 0)
            {
                framesSinceMatchAcceptAttempt--;
                return;
            }

            if (!IsAddonReady(addon))
            {
                return;
            }

            var challengeButton = addon->GetComponentButtonById(41);
            if (challengeButton is not null && challengeButton->AtkResNode is not null &&
                challengeButton->AtkResNode->IsVisible())
            {
                try
                {
                    challengeButton->ClickAddonButton(addon);
                    addon->Update(0);
                }
                catch (Exception clickEx)
                {
                    Svc.Log.Verbose(clickEx, "[TriadMatchRegistrationAutomation] Challenge button click failed");
                }
            }

            framesSinceMatchAcceptAttempt = MatchAcceptRetryCooldownFrames;

            if (TriadRunSession.PlayUntilAllCardsDropOnce)
            {
                TriadCardFarmSession.EnsureArmed();
                TriadCardFarmSession.SyncDisplay(TriadRunTarget.Resolve());
            }

            TriadRewardDropTracker.SnapshotAtMatchStart();
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, "[TriadMatchRegistrationAutomation] TryAccept failed");
        }
    }
}
