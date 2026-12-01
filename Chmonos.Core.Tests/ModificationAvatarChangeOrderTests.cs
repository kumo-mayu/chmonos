using System.Reflection;
using Chmonos.Core.Commands;
using Chmonos.Core.Models;
using Chmonos.Core.Services;
using Chmonos.Core.Storage;
using Xunit;

namespace Chmonos.Core.Tests;

/// <summary>
/// 同じ改変のアバターの変更が2本重なっても、保存した検索は改変の今のアバターの下に置かれる（Codex の点検 2026-12-01 の 4）。
/// 前は改変を書いて錠を放した後で保存した検索を書いたので、X→Y の保存した検索の書き換えが Y→Z より後に走ると、
/// 改変は Z なのに保存した検索は Y の下に残った（API の <c>PUT /v1/modifications/{id}/avatar</c> を2本同時など）。
/// 画面の改変の一覧の試験（App.Tests の ModificationAvatarChangeTests）とは別に、命令の口だけを組んで重なりを作る。
/// </summary>
public sealed class ModificationAvatarChangeOrderTests : IDisposable
{
    private const string AvatarX = "9900001";
    private const string AvatarY = "9900002";
    private const string AvatarZ = "9900003";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "bam-modavatarorder-" + Guid.NewGuid().ToString("N"));
    private readonly DataStore _store;

    public ModificationAvatarChangeOrderTests()
    {
        var paths = new AppPaths(_root);
        paths.EnsureCreated();
        _store = new DataStore(paths);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    [Fact]
    public async Task 同じ改変の変更が2本重なっても_保存した検索は最後のアバターの下に置かれる()
    {
        var service = new ModificationService(_store);
        var record = (await service.CreateAsync(AvatarX, "夏の改変"))!;
        await _store.SavedSearches.SaveAsync(new SavedSearchList
        {
            Entries =
            [
                new SearchHistoryEntry
                {
                    Name = "この改変",
                    Modules = [new SearchModuleState { Kind = "Modification", Enabled = true, Modifications = [new ModificationCondition { Avatar = AvatarX, Modifications = [record.Id] }] }],
                },
            ],
        });

        var paused = PausingModifications.Wrap(service);
        var handler = new CommandHandler(null!, null!, modifications: paused, settings: new SettingsService(_store));

        // 1本目（X→Y）は、改変を書いた直後（保存した検索を書く前）で止める
        var first = handler.ExecuteAsync(new UiCommand.ChangeModificationAvatar(record.Id, AvatarY, ClearBlueprint: false), origin: CommandOrigin.Api);
        await Gate(paused).FirstWritten.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // 2本目（Y→Z）を始める。錠が無ければ改変の書き換えまで同期で届くので、最後まで走らせて1本目を追い越させる。
        // 錠があれば1本目が抜けるまで中へ入れないので、待たずに1本目を放す（時計で待たずに、赤・緑のどちらも決まる）
        var second = handler.ExecuteAsync(new UiCommand.ChangeModificationAvatar(record.Id, AvatarZ, ClearBlueprint: false), origin: CommandOrigin.Api);
        if (Gate(paused).Calls >= 2)
        {
            await second.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Gate(paused).ReleaseFirst.SetResult();
        Assert.IsType<CommandResult.ModificationAvatarChanged>(await first.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.IsType<CommandResult.ModificationAvatarChanged>(await second.WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.Equal(AvatarZ, (await service.LoadAsync(record.Id))!.AvatarItemId);
        var condition = Assert.Single(_store.SavedSearches.Load().Entries.Single().Modules.Single().Modifications);
        Assert.Equal(AvatarZ, condition.Avatar);
        Assert.Equal([record.Id], condition.Modifications);
    }

    private static PausingModifications Gate(IModificationService proxy) => (PausingModifications)(object)proxy;

    /// <summary>
    /// 改変の口を包み、1回目の <see cref="IModificationService.ChangeAvatarAsync"/> だけを、中身が済んだ後で止める（待ちを差し込む所）。
    /// 口は大きいので、手で全部を写さず <see cref="DispatchProxy"/> で包む。
    /// </summary>
    public class PausingModifications : DispatchProxy
    {
        private IModificationService _inner = null!;
        private int _calls;

        public TaskCompletionSource FirstWritten { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource ReleaseFirst { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Calls => Volatile.Read(ref _calls);

        public static IModificationService Wrap(IModificationService inner)
        {
            var proxy = Create<IModificationService, PausingModifications>();
            ((PausingModifications)(object)proxy)._inner = inner;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            var result = targetMethod!.Invoke(_inner, args);
            if (targetMethod.Name != nameof(IModificationService.ChangeAvatarAsync))
            {
                return result;
            }

            var call = Interlocked.Increment(ref _calls);
            return call == 1 ? PauseAsync((Task<ModificationAvatarChange?>)result!) : result;
        }

        private async Task<ModificationAvatarChange?> PauseAsync(Task<ModificationAvatarChange?> inner)
        {
            var change = await inner;
            FirstWritten.SetResult();
            await ReleaseFirst.Task;
            return change;
        }
    }
}
