using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Components;
using Dalamud.Interface.Utility.Raii;
using FFXIVClientStructs.FFXIV.Client.Game;
using Lumina.Excel.Sheets;
using Saucy.ChocoboBreeding;
using Saucy.ChocoboRacing;
using Saucy.IPC;
using Saucy.Resources.Games;
using Saucy.Resources.Triad;
using System;
using System.Linq;
using System.Numerics;

namespace Saucy;

public unsafe partial class PluginUI
{
    private const uint NoRaceChocoboText = 9399;
    private static string nameSearch = string.Empty;

    private static string ChocoboDataMissingText =>
        RaceChocobo.CanRequest ? GamesStrings.ReadingYourChocobo : GamesStrings.YourChocoboCannotBeReadDuringADuty;

    private static void DrawChocoboBreedingPanel()
    {
        RaceChocobo.RequestIfMissing();
        SaucyTheme.DrawCard(GamesStrings.NextStep, null, DrawBreedingSteps);
        SaucyTheme.DrawCard(GamesStrings.Options, null, DrawBreedingOptions);
        SaucyTheme.DrawCard(GamesStrings.YourChocobo, null, DrawRaceChocobo);
        SaucyTheme.DrawCard(GamesStrings.FormsInYourBags, null, DrawBreedingForms);
    }

    private static void DrawBreedingSteps()
    {
        if (BreedingRun.IsRunning)
        {
            ImGui.TextWrapped(BreedingRun.Status);
            if (ImGui.Button($"{GamesStrings.Stop}###SaucyBreedingRunStop"))
            {
                BreedingRun.Stop();
            }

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

        if (!RaceChocobo.IsLoaded)
        {
            ImGui.TextDisabled(ChocoboDataMissingText);
            return;
        }

        DrawBreedingRunStart();
        if (!RaceChocobo.CanCover)
        {
            ImGui.TextWrapped(RaceChocobo.UnlockCoveringText);
        }

        var offered = false;
        foreach (var step in RaceChocobo.GetSteps())
        {
            if (step.Kind == BreedingStepKind.UnlockCovering)
            {
                using var disabled = ImRaii.Disabled(!Questionable.IsInstalled || Questionable.IsQuestingNow());
                if (ImGui.Button($"{GamesStrings.LetQuestionableDoTheQuest}###SaucyCoveringQuest"))
                {
                    RaceChocobo.TryStartCoveringQuest();
                }

                continue;
            }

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

    private static void DrawBreedingRunStart()
    {
        using (ImRaii.Disabled(!BreedingRun.CanStart))
        {
            if (ImGui.Button($"{GamesStrings.BreedToPedigree9Automatically}###SaucyBreedingRun"))
            {
                BreedingRun.Start();
            }
        }

        var (mgp, gil, manuals, feed) = BreedingRun.EstimateCosts();
        ImGuiComponents.HelpMarker(
            $"{GamesStrings.BreedToPedigree9AutomaticallyHelp}\n\n{Loc.Format(GamesStrings.BreedingRunCostsXMGPYGilZForManuals, mgp.ToString("N0"), gil.ToString("N0"), manuals.ToString("N0"))}" +
            (feed > 0 ? $"\n{Loc.Format(GamesStrings.FeedTrainingUpToXMGP, feed.ToString("N0"))}" : string.Empty));
    }

    private static void DrawStableErrand(BreedingStep step, int cost)
    {
        var label = step.Kind == BreedingStepKind.Retire && !RaceCfg.RetireAutomatically ? GamesStrings.TakeMeToTheTrainer
            : cost == 0 ? GamesStrings.DoThisForMe
            : Loc.Format(StableErrand.IsPaidInGil(step) ? GamesStrings.DoThisForMeXGil : GamesStrings.DoThisForMeXMGP, cost.ToString("N0"));
        using var disabled = ImRaii.Disabled(!StableErrand.CanStart || !StableErrand.CanAfford(step, cost));
        if (ImGui.Button($"{label}###SaucyStableErrand"))
        {
            StableErrand.Start(step);
        }
    }

    private static void DrawBreedingOptions()
    {
        var retire = RaceCfg.RetireAutomatically;
        if (ImGui.Checkbox($"{GamesStrings.AnswerTheRetiringQuestionsForMe}###SaucyRetireAutomatically", ref retire))
        {
            RaceCfg.RetireAutomatically = retire;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.AnswerTheRetiringQuestionsForMeHelp);
        var permissions = RaceCfg.PermissionsPerPedigree;
        ImGui.SetNextItemWidth(100f * ImGuiHelpers.GlobalScale);
        if (ImGui.InputInt($"{GamesStrings.CoveringPermissionsToCompare}###SaucyPermissionsPerPedigree", ref permissions))
        {
            RaceCfg.PermissionsPerPedigree = Math.Clamp(permissions, 1, 20);
            C.Save();
        }

        ImGui.SameLine();
        ImGuiComponents.HelpMarker(GamesStrings.CoveringPermissionsToCompareHelp);
        var gates = RaceCfg.GatesWhileWaiting;
        if (ImGui.Checkbox($"{GamesStrings.GatesWhileWaiting}###SaucyGatesWhileWaiting", ref gates))
        {
            RaceCfg.GatesWhileWaiting = gates;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.GatesWhileWaitingHelp);
        var discard = RaceCfg.DiscardLeftoverPermissions;
        if (ImGui.Checkbox($"{GamesStrings.DiscardLeftoverPermissions}###SaucyDiscardLeftoverPermissions", ref discard))
        {
            RaceCfg.DiscardLeftoverPermissions = discard;
            C.Save();
        }

        ImGuiComponents.HelpMarker(GamesStrings.DiscardLeftoverPermissionsHelp);
        if (C.ShowDebugUi)
        {
            DrawNewChocoboName();
        }

        ImGui.TextUnformatted(GamesStrings.FeedTrainingAtPedigree9);
        ImGuiComponents.HelpMarker(GamesStrings.FeedTrainingAtPedigree9Help);
        var recommended = RaceCfg.TrainRecommendedStats;
        if (ImGui.Checkbox($"{GamesStrings.RecommendedAllStatsEvenly}###SaucyTrainRecommended", ref recommended))
        {
            RaceCfg.TrainRecommendedStats = recommended;
            C.Save();
        }

        using var disabled = ImRaii.Disabled(recommended);
        for (var stat = 0; stat < 5; stat++)
        {
            var train = RaceChocobo.TrainedStats.Contains(stat);
            if (ImGui.Checkbox($"{StatName(stat)}###SaucyTrainStat{stat}", ref train))
            {
                RaceCfg.TrainedStats.Remove(stat);
                if (train)
                {
                    RaceCfg.TrainedStats.Add(stat);
                }

                C.Save();
            }
        }
    }

    private static void DrawNewChocoboName()
    {
        ImGui.TextUnformatted(GamesStrings.NewChocoboName);
        ImGuiComponents.HelpMarker(GamesStrings.NewChocoboNameHelp);
        if (DrawNameWord("First", RaceCfg.NameFirstWord, GamesStrings.Random) is { } first)
        {
            RaceCfg.NameFirstWord = first;
            C.Save();
        }

        if (RaceCfg.NameFirstWord == 0)
        {
            return;
        }

        ImGui.SameLine();
        if (DrawNameWord("Second", RaceCfg.NameSecondWord, TriadStrings.None) is { } second)
        {
            RaceCfg.NameSecondWord = second;
            C.Save();
        }
    }

    private static uint? DrawNameWord(string id, uint current, string emptyLabel)
    {
        ImGui.SetNextItemWidth(160 * ImGuiHelpers.GlobalScale);
        using var combo = ImRaii.Combo($"###SaucyChocoboName{id}", current == 0 ? emptyLabel : NamingWindow.WordText(current));
        if (!combo)
        {
            return null;
        }

        if (ImGui.IsWindowAppearing())
        {
            nameSearch = string.Empty;
            ImGui.SetKeyboardFocusHere();
        }

        ImGui.SetNextItemWidth(-1);
        ImGui.InputText($"###SaucyChocoboNameSearch{id}", ref nameSearch, 32);
        uint? picked = ImGui.Selectable(emptyLabel, current == 0) ? 0 : null;
        foreach (var (word, text) in NamingWindow.Words)
        {
            if (text.Contains(nameSearch, StringComparison.CurrentCultureIgnoreCase) && ImGui.Selectable($"{text}###{word}", word == current))
            {
                picked = word;
            }
        }

        return picked;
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
