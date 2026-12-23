using System.ComponentModel;
using Chmonos.App.Tests.Support;
using Chmonos.App.ViewModels;
using Chmonos.Core.Models;
using Xunit;

namespace Chmonos.App.Tests;

/// <summary>
/// 表示順の向きのボタンに、替えた後の向きと言い方が伝わるか。
/// 値が正しくても、知らせが値より先に出たり抜けたりすると、画面は前の向きを選んだまま残る。
/// </summary>
public class SearchSortDirectionNoticeTests
{
    /// <summary>画面の部品と同じく、知らせを受けた時にだけ値を読む。</summary>
    private sealed class Screen
    {
        private readonly SearchViewModel _search;

        public Screen(SearchViewModel search)
        {
            _search = search;
            Read();
            search.PropertyChanged += OnChanged;
        }

        public string Descending { get; private set; } = string.Empty;

        public string Ascending { get; private set; } = string.Empty;

        public bool PicksDescending { get; private set; }

        public bool PicksAscending { get; private set; }

        private void Read()
        {
            Descending = _search.DescendingLabel;
            Ascending = _search.AscendingLabel;
            PicksDescending = _search.SortsDescending;
            PicksAscending = _search.SortsAscending;
        }

        private void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            switch (e.PropertyName)
            {
                case nameof(SearchViewModel.DescendingLabel): Descending = _search.DescendingLabel; break;
                case nameof(SearchViewModel.AscendingLabel): Ascending = _search.AscendingLabel; break;
                case nameof(SearchViewModel.SortsDescending): PicksDescending = _search.SortsDescending; break;
                case nameof(SearchViewModel.SortsAscending): PicksAscending = _search.SortsAscending; break;
            }
        }

        public void ShowsTheRealSort()
        {
            Assert.Equal(_search.DescendingLabel, Descending);
            Assert.Equal(_search.AscendingLabel, Ascending);
            Assert.Equal(_search.Sort.Descending, PicksDescending);
            Assert.Equal(!_search.Sort.Descending, PicksAscending);
        }
    }

    private static async Task<SearchViewModel> StartAsync(TestApp app)
    {
        await app.AddItemAsync(Make.Item("9900801", "作り物のい"));
        await app.AddItemAsync(Make.Item("9900802", "作り物のあ"));
        return (await app.StartAsync()).Search;
    }

    [Fact]
    public Task どの項目からどの項目へ替えても_向きのボタンは実際の向きを指す() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        var screen = new Screen(search);

        foreach (var from in search.SortFields.ToList())
        {
            foreach (var to in search.SortFields.ToList())
            {
                search.SortField = from;
                screen.ShowsTheRealSort();
                search.SortField = to;
                screen.ShowsTheRealSort();
            }
        }
    });

    [Fact]
    public Task 取り込みの結果から開くと_向きのボタンは新しい順を指す() => TestApp.Run(async app =>
    {
        var search = await StartAsync(app);
        search.SortField = search.SortFields.First(field => field.Kind == SortKind.Name);
        var screen = new Screen(search);

        search.ShowRecentlyAddedFirst();

        screen.ShowsTheRealSort();
        Assert.True(screen.PicksDescending);
        Assert.Equal("新しい順", screen.Descending);
    });
}
