using FluentTaskScheduler.Tests.Support;
using FluentTaskScheduler.Updates;

namespace FluentTaskScheduler.Tests.Updates;

public class UpdateServiceTests
{
    private readonly FakeUpdater _updater = new();
    private readonly FakeAppLifetime _app = new();
    private readonly ScriptedPrompts _prompts = new();
    private readonly WaitingTime _time = new();

    // For how long nothing may arrive before a check is given up.
    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(5);

    // What is done by now may still take a moment on another thread. Without a limit a mistake would stop the tests for good.
    private static readonly TimeSpan Moment = TimeSpan.FromSeconds(10);

    private UpdateService NewService() => new(_updater, _app, _time);

    private static UpdateCheck Ready => new(UpdateStatus.Ready, "2.0.0");

    [Fact]
    public async Task WithNothingNewer_TheAppIsUpToDate()
    {
        Assert.Equal(new UpdateCheck(UpdateStatus.UpToDate), await NewService().CheckAsync());
    }

    [Fact]
    public async Task ANewerRelease_IsDownloaded_AndReportedReady()
    {
        _updater.Available = "2.0.0";

        Assert.Equal(new UpdateCheck(UpdateStatus.Ready, "2.0.0"), await NewService().CheckAsync());
    }

    [Fact]
    public async Task ACopyThatCannotUpdateItself_SaysSo_WithoutLooking()
    {
        _updater.CanUpdate = false;

        Assert.Equal(new UpdateCheck(UpdateStatus.Unavailable), await NewService().CheckAsync());
        Assert.Equal(0, _updater.Checks);
    }

    [Fact]
    public async Task AFailure_ComesBackAsAResult_AndTheNextCheckTriesAgain()
    {
        UpdateService service = NewService();
        _updater.Failure = new HttpRequestException("No such host is known.");

        Assert.Equal(new UpdateCheck(UpdateStatus.Failed, Error: "No such host is known."), await service.CheckAsync());

        _updater.Failure = null;
        _updater.Available = "2.0.0";

        Assert.Equal(UpdateStatus.Ready, (await service.CheckAsync()).Status);
        Assert.Equal(2, _updater.Checks);
    }

    /// <summary>A connection that broke while the computer slept: nothing arrives any more, and nothing says so.</summary>
    [Fact]
    public async Task ADownloadOnWhichNothingArrives_IsGivenUp_AndTheNextCheckTriesAgain()
    {
        UpdateService service = NewService();
        _updater.Hold = new TaskCompletionSource();

        Task<UpdateCheck> check = service.CheckAsync();
        await _updater.Progress;
        _time.Advance(Patience);

        Assert.Equal(new UpdateCheck(UpdateStatus.Failed, Error: new TimeoutException().Message), await check.WaitAsync(Moment));

        _updater.Hold = null;
        _updater.Available = "2.0.0";
        Assert.Equal(UpdateStatus.Ready, (await service.CheckAsync()).Status);
    }

    [Fact]
    public async Task ADownloadThatIsOnlySlow_IsWaitedFor()
    {
        _updater.Available = "2.0.0";
        var download = new TaskCompletionSource();
        _updater.Hold = download;

        Task<UpdateCheck> check = NewService().CheckAsync();
        Action somethingArrives = await _updater.Progress;
        for (int minutes = 0; minutes < 60; minutes += 4)
        {
            _time.Advance(TimeSpan.FromMinutes(4));
            somethingArrives();
        }
        download.SetResult();

        Assert.Equal(Ready, await check);
    }

    [Fact]
    public async Task ACheckAskedForWhileOneIsRunning_JoinsIt()
    {
        UpdateService service = NewService();
        var download = new TaskCompletionSource();
        _updater.Hold = download;
        _updater.Available = "2.0.0";

        Task<UpdateCheck> first = service.CheckAsync();
        Task<UpdateCheck> second = service.CheckAsync();
        download.SetResult();

        Assert.Equal(await first, await second);
        Assert.Equal(1, _updater.Checks);
    }

    [Fact]
    public async Task TheCheckAfterStart_IsMadeOnce_AndEveryCallerGetsItsResult()
    {
        UpdateService service = NewService();
        _updater.Available = "2.0.0";

        UpdateCheck first = await service.CheckAfterStartAsync();
        UpdateCheck second = await service.CheckAfterStartAsync();

        Assert.Equal(new UpdateCheck(UpdateStatus.Ready, "2.0.0"), first);
        Assert.Equal(first, second);
        Assert.Equal(1, _updater.Checks);
    }

    /// <summary>An app that starts with Windows is often there before the computer is online, and then runs for weeks.</summary>
    [Fact]
    public async Task ACheckAfterStartThatFails_IsMadeAgain_UntilOneWorks()
    {
        UpdateService service = NewService();
        _updater.Failure = new HttpRequestException("No such host is known.");

        Task<UpdateCheck> afterStart = service.CheckAfterStartAsync();
        foreach (int minutes in (int[])[1, 10])
        {
            Assert.Equal(TimeSpan.FromMinutes(minutes), await _time.NextWaitAsync(exceptFor: Patience));
            _time.Advance(TimeSpan.FromMinutes(minutes));
        }
        Assert.Equal(TimeSpan.FromHours(1), await _time.NextWaitAsync(exceptFor: Patience));
        _updater.Failure = null;
        _updater.Available = "2.0.0";
        _time.Advance(TimeSpan.FromHours(1));

        Assert.Equal(Ready, await afterStart.WaitAsync(Moment));
        Assert.Equal(4, _updater.Checks);
        Assert.Same(await afterStart, await service.CheckAfterStartAsync());
    }

    [Fact]
    public async Task ACheckAfterStartThatKeepsFailing_IsLeftAtThat()
    {
        _updater.Failure = new HttpRequestException("No such host is known.");

        Task<UpdateCheck> afterStart = NewService().CheckAfterStartAsync();
        for (int repeated = 0; repeated < 3; repeated++) _time.Advance(await _time.NextWaitAsync(exceptFor: Patience));

        Assert.Equal(new UpdateCheck(UpdateStatus.Failed, Error: "No such host is known."), await afterStart.WaitAsync(Moment));
        Assert.Equal(4, _updater.Checks);
    }

    [Fact]
    public async Task ACheckByHandThatWorks_EndsTheOnesAfterStart_AndWhatItFoundIsOfferedOnce()
    {
        UpdateService service = NewService();
        _updater.Failure = new HttpRequestException("No such host is known.");
        Task<UpdateCheck> afterStart = service.CheckAfterStartAsync();
        await _time.NextWaitAsync(exceptFor: Patience);

        _updater.Failure = null;
        _updater.Available = "2.0.0";
        await service.OfferRestartAsync(_prompts, await service.CheckAsync());
        await service.OfferRestartAsync(_prompts, await afterStart.WaitAsync(Moment)); // without any time passing

        Assert.Single(_prompts.Shown);
        _time.Advance(TimeSpan.FromDays(1));
        Assert.Equal(2, _updater.Checks);
    }

    [Fact]
    public async Task WhatOneCheckFound_IsOfferedOnce_HoweverManyGotThatCheck()
    {
        UpdateService service = NewService();
        _updater.Available = "2.0.0";
        var download = new TaskCompletionSource();
        _updater.Hold = download;

        Task<UpdateCheck> afterStart = service.CheckAfterStartAsync();
        Task<UpdateCheck> byHand = service.CheckAsync();
        download.SetResult();
        await service.OfferRestartAsync(_prompts, await afterStart);
        await service.OfferRestartAsync(_prompts, await byHand);
        await service.OfferRestartAsync(_prompts, await service.CheckAfterStartAsync());

        Assert.Single(_prompts.Shown);
        Assert.Equal(1, _updater.InstallerStarts);
    }

    [Fact]
    public async Task ANewCheck_OffersAgainWhatAnEarlierOneFound()
    {
        UpdateService service = NewService();
        _updater.Available = "2.0.0";
        _prompts.Confirm = false;

        await service.OfferRestartAsync(_prompts, await service.CheckAfterStartAsync());
        await service.OfferRestartAsync(_prompts, await service.CheckAsync());

        Assert.Equal(2, _prompts.Shown.Count);
        Assert.Equal(2, _updater.Checks);
    }

    [Fact]
    public async Task AgreeingToRestart_StartsTheInstaller_ThenExitsTheAppTheRegularWay()
    {
        await NewService().OfferRestartAsync(_prompts, Ready);

        Assert.Equal(["Dialog.UpdateAvailable.Title: Dialog.UpdateAvailable.ContentFormat [Dialog.UpdateAvailable.RestartNow] [Dialog.Common.Later]"], _prompts.Shown);
        Assert.Equal(1, _updater.InstallerStarts);
        Assert.True(_app.ExitRequested);
    }

    [Fact]
    public async Task AnInstallationForAllUsers_IsOfferedTheUpdateToo_AndHearsOfTheAdministratorRightsBeforehand()
    {
        _updater.NeedsAdministrator = true;

        await NewService().OfferRestartAsync(_prompts, Ready);

        Assert.Equal(
            ["Dialog.UpdateAvailable.Title: Dialog.UpdateAvailable.ContentFormat\n\nDialog.UpdateAvailable.NeedsAdministrator [Dialog.UpdateAvailable.RestartNow] [Dialog.Common.Later]"],
            _prompts.Shown);
        Assert.Equal(1, _updater.InstallerStarts);
    }

    [Fact]
    public async Task DecliningToRestart_ChangesNothing()
    {
        _prompts.Confirm = false;

        await NewService().OfferRestartAsync(_prompts, Ready);

        Assert.Equal(0, _updater.InstallerStarts);
        Assert.False(_app.ExitRequested);
    }

    [Fact]
    public async Task WhenTheInstallerCannotBeStarted_TheUserIsTold_AndTheAppKeepsRunning()
    {
        _updater.Failure = new Exception("Update.exe process exited too soon (1).");

        await NewService().OfferRestartAsync(_prompts, Ready);

        Assert.Equal("Error: Settings.UpdateApplyFailed.Content", _prompts.Shown.Last());
        Assert.False(_app.ExitRequested);
    }
}
