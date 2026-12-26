    [Fact]
    public void Resolve_ProductionOverload_StillUsesExecutableBase()
    {
        // The one-argument overload must keep resolving relative to the
        // running executable's folder (backwards compatibility).
        string resolved = TargetPathResolver.Resolve("doc.txt");

        Assert.StartsWith(
            Path.GetFullPath(AppContext.BaseDirectory), resolved);
    }
}
