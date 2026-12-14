using System;
using System.ComponentModel.Design;
using System.Runtime.InteropServices;
using System.Threading;
using GhostTextVsix.Diagnostics;
using GhostTextVsix.Editor;
using GhostTextVsix.LocalAi;
using GhostTextVsix.Settings;
using Microsoft.VisualStudio.ComponentModelHost;
using Microsoft.VisualStudio.Editor;
using Microsoft.VisualStudio.Settings;
using Microsoft.VisualStudio.Shell;
using Microsoft.VisualStudio.Shell.Interop;
using Microsoft.VisualStudio.Shell.Settings;
using Microsoft.VisualStudio.TextManager.Interop;
using Task = System.Threading.Tasks.Task;

namespace GhostTextVsix;

/// <summary>
/// 拡張機能の入口。コードファイルを開いたときか、ボタンを押したときに読み込まれる。
/// </summary>
[PackageRegistration(UseManagedResourcesOnly = true, AllowsBackgroundLoading = true)]
[ProvideMenuResource("Menus.ctmenu", 1)]
[ProvideOptionPage(typeof(RecodeOptionsPage), "re:code", "全般", 0, 0, true)]
[ProvideAutoLoad(Guids.CodeEditorContextString, PackageAutoLoadFlags.BackgroundLoad)]
[ProvideUIContextRule(
    Guids.CodeEditorContextString,
    "re:code のコード編集中",
    "code | cpp",
    new[] { "code", "cpp" },
    new[] { "ActiveEditorContentType:code", "ActiveEditorContentType:C/C++" })]
[Guid(Guids.PackageString)]
public sealed class RecodePackage : AsyncPackage
{
    private LocalAiController _localAi;
    private RecodeSettings _settings;
    private RecodeOptionsPage _options;
    private OleMenuCommand _toggleCommand;
    private IVsStatusbar _statusBar;

    protected override async Task InitializeAsync(
        CancellationToken cancellationToken,
        IProgress<ServiceProgressData> progress)
    {
        await JoinableTaskFactory.SwitchToMainThreadAsync(cancellationToken);
        var componentModel = await this.GetServiceAsync<SComponentModel, IComponentModel>();
        var outputWindow = await this.GetServiceAsync<SVsOutputWindow, IVsOutputWindow>();
        var commands = await this.GetServiceAsync<IMenuCommandService, OleMenuCommandService>();
        _statusBar = await this.GetServiceAsync<SVsStatusbar, IVsStatusbar>();
        componentModel.GetService<RecodeLogger>().Initialize(outputWindow);
        DeleteLegacySettings();

        _settings = componentModel.GetService<RecodeSettings>();
        _options = (RecodeOptionsPage)GetDialogPage(typeof(RecodeOptionsPage));
        _settings.Apply(_options);
        _options.Applied += OnOptionsApplied;

        _localAi = componentModel.GetService<LocalAiController>();
        _localAi.Changed += OnLocalAiChanged;
        _localAi.RestartNeeded += OnRestartNeeded;
        AddCommands(commands);
        if (_options.IsLocalAiEnabled)
        {
            _localAi.Start();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && _localAi != null)
        {
            _localAi.Changed -= OnLocalAiChanged;
            _localAi.RestartNeeded -= OnRestartNeeded;
            _options.Applied -= OnOptionsApplied;
            _localAi.Dispose();
        }

        base.Dispose(disposing);
    }

    private void AddCommands(OleMenuCommandService commands)
    {
        var commandSet = new Guid(Guids.CommandSetString);
        _toggleCommand = new OleMenuCommand(
            (_, _) => ToggleLocalAi(), new CommandID(commandSet, PackageIds.ToggleLocalAiCommand));
        commands.AddCommand(_toggleCommand);
        commands.AddCommand(new OleMenuCommand(
            GenerateCompletion, new CommandID(commandSet, PackageIds.GenerateCompletionCommand)));
        commands.AddCommand(new OleMenuCommand(
            (_, _) => ShowOptionPage(typeof(RecodeOptionsPage)),
            new CommandID(commandSet, PackageIds.OpenSettingsCommand)));
    }

    private void ToggleLocalAi()
    {
        ReloadOptions();
        var isEnabled = _localAi.State is LocalAiState.Stopped or LocalAiState.Failed;
        if (isEnabled)
        {
            _localAi.Start();
        }
        else
        {
            _localAi.Stop();
        }

        // 次に Visual Studio を開いたときも、同じ状態から始める。
        _options.IsLocalAiEnabled = isEnabled;
        _options.SaveSettingsToStorage();
    }

    private void GenerateCompletion(object sender, EventArgs args)
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        if (_localAi.State is LocalAiState.Stopped or LocalAiState.Failed)
        {
            ToggleLocalAi();
            return;
        }

        var textManager = this.GetService<SVsTextManager, IVsTextManager>();
        var componentModel = this.GetService<SComponentModel, IComponentModel>();
        if (textManager.GetActiveView(1, null, out var activeView) < 0 || activeView == null)
        {
            return;
        }

        var view = componentModel.GetService<IVsEditorAdaptersFactoryService>().GetWpfTextView(activeView);
        if (view != null && view.Properties.TryGetProperty(typeof(GhostTextController), out GhostTextController controller))
        {
            controller.RequestNow();
        }
    }

    private void OnOptionsApplied(object sender, EventArgs args)
    {
        if (_settings.Apply(_options))
        {
            _localAi.Restart();
        }
    }

    /// <summary>
    /// 別の Visual Studio で変えた設定を読み直す。ローカル AI は全体で1つだけ動かすので、
    /// 古い設定のまま起動すると、別の Visual Studio が選んだモデルを止めてしまう。
    /// </summary>
    private void ReloadOptions()
    {
        _options.LoadSettingsFromStorage();
        _settings.Apply(_options);
    }

    private void OnRestartNeeded(object sender, EventArgs args)
    {
        JoinableTaskFactory.RunAsync(async () =>
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
            ReloadOptions();
            _localAi.Start();
        }).FileAndForget("re-code/local-ai-restart");
    }

    private void OnLocalAiChanged(object sender, EventArgs args)
    {
        JoinableTaskFactory.RunAsync(async () =>
        {
            await JoinableTaskFactory.SwitchToMainThreadAsync(DisposalToken);
            ShowLocalAiState();
        }).FileAndForget("re-code/local-ai-state");
    }

    /// <summary>
    /// ローカル AI の状態を、ボタンと（必要なときだけ）ステータスバーに反映する。
    /// </summary>
    private void ShowLocalAiState()
    {
        ThreadHelper.ThrowIfNotOnUIThread();
        _toggleCommand.Checked = _localAi.State is LocalAiState.Preparing or LocalAiState.Running;
        switch (_localAi.State)
        {
            case LocalAiState.Preparing:
                _toggleCommand.Text = _localAi.DownloadProgress is double progress
                    ? $"AI 補完（取得中 {progress:0%}）"
                    : "AI 補完（準備中）";
                break;
            case LocalAiState.Failed:
                _toggleCommand.Text = "AI 補完";
                _statusBar.SetText($"re:code: {_localAi.ErrorMessage}");
                break;
            default:
                _toggleCommand.Text = "AI 補完";
                break;
        }
    }

    /// <summary>
    /// 以前のバージョンの設定には API キーが残っているので、削除する。
    /// </summary>
    private void DeleteLegacySettings()
    {
        var store = new ShellSettingsManager(this).GetWritableSettingsStore(SettingsScope.UserSettings);
        foreach (var path in new[]
        {
            @"DialogPage\GhostTextVsix.Settings.DeepSeekOptionsPage",
            @"ApplicationPrivateSettings\GhostTextVsix\Settings\DeepSeekOptionsPage"
        })
        {
            if (store.CollectionExists(path))
            {
                store.DeleteCollection(path);
            }
        }
    }
}
