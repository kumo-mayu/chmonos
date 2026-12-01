using Chmonos.App.Services;
using Chmonos.Core.Storage;

namespace Chmonos.App.Tests;

public sealed class WindowTitleTests
{
    [Fact]
    public void 普段の起動では_題はアプリの名前だけ()
    {
        Assert.Equal("Chmonos", WindowTitle.For(new StoreRoot(@"D:\storage\chmonos", StoreRootSource.Configured), defaultRootOverridden: false));
        Assert.Equal("Chmonos", WindowTitle.For(new StoreRoot(@"C:\Users\a\AppData\Local\Chmonos", StoreRootSource.Default), defaultRootOverridden: false));
    }

    [Fact]
    public void 環境変数で開いた写しは_保存先のフォルダ名を添える()
    {
        Assert.Equal("Chmonos [showcase]",
            WindowTitle.For(new StoreRoot(@"C:\Users\a\AppData\Local\Chmonos-sandboxes\showcase\", StoreRootSource.Environment), defaultRootOverridden: false));
    }

    [Fact]
    public void 既定の場所を差し替えた起動も_写しとして名前を添える()
    {
        Assert.Equal("Chmonos [movecheck]",
            WindowTitle.For(new StoreRoot(@"C:\work\movecheck", StoreRootSource.Configured), defaultRootOverridden: true));
    }

    [Fact]
    public void ドライブの根ではパスをそのまま出す()
    {
        Assert.Equal(@"Chmonos [E:\]", WindowTitle.For(new StoreRoot(@"E:\", StoreRootSource.Environment), defaultRootOverridden: false));
    }
}
