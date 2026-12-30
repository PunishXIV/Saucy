using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Utility.Raii;
using ECommons.Reflection;
using Saucy.IPC;
using Saucy.Resources.Dependencies;
using System;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
namespace Saucy;

internal static class PluginDependenciesUi
{
    public const string VeynRepositoryUrl = "https://puni.sh/api/repository/veyn";

    private static string? installing;

    public static DependencyEntry BossModPlugin(string description) =>
        new(
            "Boss Mod",
            IPCNames.BossMod,
            description,
            VeynRepositoryUrl,
            [],
            () => BossMod.IsInstalled);

    public static DependencyEntry MappingTheRealmPlugin(string description) =>
        new(
            "MappingTheRealm",
            IPCNames.MappingTheRealm,
            description,
            "https://love.puni.sh/ment.json",
            [],
            () => MappingTheRealm.IsInstalled);

    public static DependencyEntry QuestionablePlugin(string description) =>
        new(
            "Questionable",
            "Questionable",
            description,
            "https://love.puni.sh/ment.json",
            [],
            () => Questionable.IsInstalled);

    public static DependencyEntry AutoRetainerPlugin(string description) =>
        new(
            "AutoRetainer",
            IPCNames.AutoRetainer,
            description,
            "https://love.puni.sh/ment.json",
            [],
            () => AutoRetainerIpc.IsInstalled);

    public static void Draw(string intro, ReadOnlySpan<DependencyEntry> dependencies)
    {
        ImGui.TextWrapped(intro);
        ImGui.Dummy(new(0, 4));

        foreach (var entry in dependencies)
        {
            DrawDependency(entry);
            ImGui.Dummy(new(0, 6));
        }
    }

    private static void DrawDependency(DependencyEntry entry)
    {
        using var id = ImRaii.PushId(entry.InternalName);
        var state = GetState(entry.InternalName, entry.IsInstalled);

        ImGui.TextColored(SaucyTheme.SectionTitle, entry.DisplayName);
        ImGui.TextWrapped(entry.Description);

        ImGui.Spacing();
        DrawStatus(entry, state);

        if (state == DependencyState.Ready)
        {
            return;
        }

        var repoAdded = IsRepositoryAdded(entry);
        var showAddRepo = !repoAdded && state == DependencyState.NotInstalled;
        var showInstall = state == DependencyState.NotInstalled;

        if (!showAddRepo && !showInstall)
        {
            return;
        }

        ImGui.Spacing();
        var firstButton = true;

        if (showAddRepo)
        {
            if (ImGui.Button(DependenciesStrings.AddRepository))
            {
                TryAddRepository(entry);
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.Format(DependenciesStrings.AddXToCustomPluginRepositories, entry.PrimaryRepositoryUrl));
            }

            firstButton = false;
        }

        if (showInstall)
        {
            if (!firstButton)
            {
                ImGui.SameLine();
            }

            using (ImRaii.Disabled(installing != null))
            {
                if (ImGui.Button(installing == entry.InternalName ? DependenciesStrings.Installing : DependenciesStrings.InstallPlugin))
                {
                    TryInstallPlugin(entry);
                }
            }

            if (ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(Loc.Format(DependenciesStrings.InstallXFromItsPluginRepository, entry.DisplayName));
            }
        }
    }

    private static bool IsRepositoryAdded(DependencyEntry entry)
    {
        foreach (var url in entry.RepositoryUrls)
        {
            if (DalamudReflector.HasRepo(url))
            {
                return true;
            }
        }

        return false;
    }

    private static void TryAddRepository(DependencyEntry entry)
    {
        if (DalamudReflector.HasRepo(entry.PrimaryRepositoryUrl))
        {
            Svc.Chat.Print(Loc.Format(DependenciesStrings.XRepositoryIsAlreadyAdded, entry.DisplayName));
            return;
        }

        DalamudReflector.AddRepo(entry.PrimaryRepositoryUrl, true);
        DalamudReflector.SaveDalamudConfig();
        DalamudReflector.ReloadPluginMasters();
        Svc.Chat.Print(Loc.Format(DependenciesStrings.AddedXRepository, entry.DisplayName));
    }

    private static void TryInstallPlugin(DependencyEntry entry)
    {
        var repoUrl = entry.RepositoryUrls.FirstOrDefault(DalamudReflector.HasRepo) ?? entry.PrimaryRepositoryUrl;
        _ = InstallPluginAsync(entry, repoUrl);
    }

    private static async Task InstallPluginAsync(DependencyEntry entry, string repoUrl)
    {
        var installed = false;
        installing = entry.InternalName;
        try
        {
            installed = await DalamudReflector.AddPlugin(repoUrl, entry.InternalName);
        }
        catch (Exception ex)
        {
            Svc.Log.Error(ex, $"[Saucy] Could not install {entry.InternalName}");
        }
        finally
        {
            installing = null;
        }

        if (installed)
        {
            Svc.Chat.Print(Loc.Format(DependenciesStrings.InstalledX, entry.DisplayName));
        }
        else
        {
            Svc.Chat.PrintError(Loc.Format(DependenciesStrings.CouldNotInstallXCheckThePluginInstallerForDetails, entry.DisplayName));
        }
    }

    private static void DrawStatus(DependencyEntry entry, DependencyState state)
    {
        switch (state)
        {
            case DependencyState.Ready:
                DrawStatusLine(FontAwesomeIcon.Check, SaucyTheme.BodyTextAccent, DependenciesStrings.Installed);
                break;
            case DependencyState.InstalledNotLoaded:
            case DependencyState.Outdated:
                DrawStatusLine(FontAwesomeIcon.ExclamationTriangle, Theme.Warning,
                    state == DependencyState.Outdated ? DependenciesStrings.UpdateNeeded : DependenciesStrings.InstalledButNotLoaded);
                ImGui.SameLine();
                if (state == DependencyState.Outdated)
                {
                    if (ImGui.Button(DependenciesStrings.OpenInstaller))
                    {
                        Svc.PluginInterface.OpenPluginInstallerTo(PluginInstallerOpenKind.InstalledPlugins, string.Empty);
                    }
                }
                else if (ImGui.Button(DependenciesStrings.Enable))
                {
                    Svc.Commands.ProcessCommand($"/xlenableplugin \"{entry.InternalName}\"");
                }
                break;
            default:
                DrawStatusLine(FontAwesomeIcon.Times, Theme.Warning, DependenciesStrings.NotInstalled);
                break;
        }
    }

    private static void DrawStatusLine(FontAwesomeIcon icon, Vector4 color, string text) =>
        ImGuiLayout.DrawStatusIconText(icon, color, text);

    private static DependencyState GetState(string internalName, Func<bool> isReady)
    {
        if (isReady())
        {
            return DependencyState.Ready;
        }

        if (internalName == IPCNames.MappingTheRealm && MappingTheRealm.IsOutdated)
        {
            return DependencyState.Outdated;
        }

        var plugin = Svc.PluginInterface.InstalledPlugins.FirstOrDefault(x => x.InternalName == internalName);
        if (plugin != null)
        {
            return DependencyState.InstalledNotLoaded;
        }

        return DependencyState.NotInstalled;
    }

    private enum DependencyState
    {
        NotInstalled,
        InstalledNotLoaded,
        Outdated,
        Ready
    }

    internal sealed record DependencyEntry
    (
        string DisplayName,
        string InternalName,
        string Description,
        string PrimaryRepositoryUrl,
        string[] AlternateRepositoryUrls,
        Func<bool> IsInstalled)
    {
        public string[] RepositoryUrls
            => AlternateRepositoryUrls.Length == 0
                ? [PrimaryRepositoryUrl]
                : [PrimaryRepositoryUrl, .. AlternateRepositoryUrls];
    }
}
