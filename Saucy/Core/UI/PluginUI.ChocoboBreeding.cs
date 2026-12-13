using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Colors;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.Resources.Games;
using System;
using System.Linq;
using System.Numerics;

namespace Saucy;

public unsafe partial class PluginUI
{
    private const uint NoRaceChocoboText = 9399;

    private static string ChocoboDataMissingText =>
        RaceChocobo.CanRequest ? GamesStrings.ReadingYourChocobo : GamesStrings.YourChocoboCannotBeReadDuringADuty;

    private static void DrawChocoboBreedingPanel()
    {
        RaceChocobo.RequestOnce();
        SaucyTheme.DrawCard(GamesStrings.NextStep, null, DrawBreedingSteps);
        SaucyTheme.DrawCard(GamesStrings.YourChocobo, null, DrawRaceChocobo);
        SaucyTheme.DrawCard(GamesStrings.FormsInYourBags, null, DrawBreedingForms);
    }

    private static void DrawBreedingSteps()
    {
        if (!RaceChocobo.IsLoaded)
        {
            ImGui.TextDisabled(ChocoboDataMissingText);
            return;
        }

        if (StableErrand.IsRunning)
        {
            ImGui.TextUnformatted(Loc.T(StableErrand.Status));
            if (ImGui.Button($"{GamesStrings.Stop}###SaucyStableStop"))
            {
                StableErrand.Stop();
            }

            return;
        }

        var offered = false;
        foreach (var step in RaceChocobo.GetSteps())
        {
            if (step.Kind != BreedingStepKind.Race)
            {
                ImGui.TextWrapped(RaceChocobo.Describe(step));
                if (!offered && StableErrand.TryGetCost(step, out var cost))
                {
                    offered = true;
                    DrawStableErrand(step, cost);
                }
            }
            else if (ChocoboRacingSession.IsEnabled && RaceCfg.RankGoal > 0)
            {
                ImGui.TextUnformatted(Loc.Format(GamesStrings.RaceUntilRankX, RaceCfg.RankGoal));
                ImGui.SameLine();
                ImGui.TextDisabled(Loc.T(ChocoboRacingSession.Status));
            }
            else if (ImGui.Button($"{RaceChocobo.Describe(step)}###SaucyRaceUntilRank"))
            {
                ChocoboRacingSession.SetEnabled(true, step.Number);
            }
        }
    }

    private static void DrawStableErrand(BreedingStep step, int cost)
    {
        if (step.Kind is BreedingStepKind.Retire or BreedingStepKind.Collect)
        {
            using var disabled = ImRaii.Disabled(!StableErrand.CanStart);
            if (ImGui.Button($"{(step.Kind == BreedingStepKind.Retire ? GamesStrings.TakeMeToTheTrainer : GamesStrings.DoThisForMe)}###SaucyStableDirect"))
            {
                StableErrand.Start(step);
            }

            return;
        }

        const string popupId = "###SaucyStableConfirm";
        var inGil = StableErrand.IsPaidInGil(step);
        var label = cost == 0
            ? GamesStrings.DoThisForMe
            : Loc.Format(inGil ? GamesStrings.DoThisForMeXGil : GamesStrings.DoThisForMeXMGP, cost.ToString("N0"));
        using (ImRaii.Disabled(!StableErrand.CanStart || !StableErrand.CanAfford(step, cost)))
        {
            if (ImGui.Button($"{label}###SaucyStableErrand"))
            {
                ImGui.OpenPopup(popupId);
            }
        }

        using var popup = ImRaii.Popup(popupId);
        if (!popup)
        {
            return;
        }

        ImGui.PushTextWrapPos(ImGui.GetFontSize() * 28);
        ImGui.TextUnformatted(RaceChocobo.Describe(step));
        if (step.Kind == BreedingStepKind.UnlearnAbility)
        {
            ImGui.TextUnformatted(RaceChocobo.Describe(step with { Kind = BreedingStepKind.TeachDressage }));
        }

        if (step.Kind == BreedingStepKind.Register)
        {
            ImGui.TextUnformatted(GamesStrings.TheNameIsPickedAtRandom);
        }

        if (cost > 0)
        {
            ImGui.TextUnformatted(Loc.Format(inGil ? GamesStrings.SaucySpendsAtMostXGil : GamesStrings.SaucySpendsAtMostXMGP, cost.ToString("N0")));
        }

        if (step.Kind is not (BreedingStepKind.BuyPermission or BreedingStepKind.BuyFirstForm))
        {
            ImGui.TextColored(ImGuiColors.DalamudOrange, GamesStrings.ThisCannotBeUndone);
        }

        ImGui.PopTextWrapPos();
        if (ImGui.Button($"{GamesStrings.Confirm}###SaucyStableYes"))
        {
            StableErrand.Start(step);
            ImGui.CloseCurrentPopup();
        }

        ImGui.SameLine();
        if (ImGui.Button($"{GamesStrings.Cancel}###SaucyStableNo"))
        {
            ImGui.CloseCurrentPopup();
        }
    }

    private static void DrawRaceChocobo()
    {
        if (!RaceChocobo.IsLoaded)
        {
            ImGui.TextDisabled(ChocoboDataMissingText);
            return;
        }

        var manager = RaceChocoboManager.Instance();
        if (manager->Rank == 0)
        {
            ImGui.TextDisabled(Svc.Data.GetExcelSheet<Addon>().GetRow(NoRaceChocoboText).Text.ToString());
            return;
        }

        var rating = manager->GetRating();
        ImGui.TextUnformatted(Loc.Format(GamesStrings.RankXExpYOfZ, manager->Rank, manager->ExperienceCurrent, manager->ExperienceMax));
        ImGui.TextUnformatted(Loc.Format(GamesStrings.PedigreeXRatingYClassZ, manager->GetPedigreeLevel(), rating, RaceClassName(rating)));
        ImGui.TextUnformatted(Loc.Format(GamesStrings.TrainingSessionsLeftX, manager->SessionsAvailable));
        ImGui.TextUnformatted($"{GamesStrings.Abilities}: {RaceChocobo.AbilityName(manager->AbilityHereditary)}, {RaceChocobo.AbilityName(manager->AbilityLearned)}");

        RaceChocoboAttributeValues current, maximum, stars;
        manager->GetAttributesCurrent(&current);
        manager->GetAttributesMaximum(&maximum);
        manager->GetAttributesStars(&stars);
        using var table = ImRaii.Table("###SaucyChocoboStats", 3, ImGuiTableFlags.SizingFixedFit);
        if (!table)
        {
            return;
        }

        for (var i = 0; i < 5; i++)
        {
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(StatName(i));
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(StarText((int)stars.Values[i] + 1));
            ImGui.TableNextColumn();
            ImGui.ProgressBar((float)current.Values[i] / Math.Max(1, maximum.Values[i]), new Vector2(160, 0) * ImGuiHelpers.GlobalScale,
                $"{current.Values[i]} / {maximum.Values[i]}");
        }
    }

    private static void DrawBreedingForms()
    {
        var forms = RaceChocobo.GetForms();
        if (forms.Count == 0)
        {
            ImGui.TextDisabled(GamesStrings.NoRegistrationFormsInYourBags);
            return;
        }

        foreach (var form in forms)
        {
            ImGui.TextUnformatted(RaceChocobo.ItemName(form.ItemId));
            if (form.Kind == FormKind.Proof)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(RaceChocobo.FormatDate(form.ReadyAt));
                continue;
            }

            if (form.Kind != FormKind.Fledgling)
            {
                ImGui.SameLine();
                ImGui.TextDisabled(Loc.Format(GamesStrings.BreedingCapacityX, form.Capacity));
            }

            if (form.SireStars is { } sire && form.DamStars is { } dam)
            {
                ImGuiComponents.HelpMarker(string.Join('\n',
                    Enumerable.Range(0, 5)
                        .Select(i => $"{StatName(i)}: ♂ {StarText(sire[i])}  ♀ {StarText(dam[i])}")
                        .Append($"{GamesStrings.Abilities}: {RaceChocobo.AbilityName(form.Ability)}")));
            }
        }
    }

    private static string StatName(int index) => Svc.Data.GetExcelSheet<RacingChocoboParam>().GetRow((uint)index).Name.ToString();

    private static string StarText(int stars) => new string('★', stars) + new string('☆', 4 - stars);

    private static string RaceClassName(int rating)
    {
        foreach (var row in Svc.Data.GetExcelSheet<ChocoboRaceRank>())
        {
            if (row.RatingMin > 0 && rating >= row.RatingMin && rating <= row.RatingMax && row.Name.RowId != 0)
            {
                return row.Name.Value.Text.ToString();
            }
        }

        return "-";
    }
}
