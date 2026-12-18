namespace WiimControl;

sealed record TidalMixes(List<TidalItem> Mixes, List<TidalItem> NewArrivals);

sealed partial class WiimController
{
    private const string TidalNeededScope = "recommendations.read";
    private const int TidalRelatedMost = 12;

    private string _tidalScopes = string.Empty;

    internal bool TidalNeedsRelink => TidalLinked && !_tidalScopes.Split(' ').Contains(TidalNeededScope);

    private void NoteTidalScopes(string scopes)
    {
        if (scopes.Length == 0 || scopes == _tidalScopes) return;
        _tidalScopes = scopes;
        SaveConfig();
    }

    private async Task<List<(string Type, string Id)>?> TidalMixRefsAsync(string kind)
    {
        if (await TidalRefPageAsync($"/{kind}/me/relationships/items", [], null).ConfigureAwait(false) is not { } page) return null;
        return page.Refs.Where(r => r.Type == "playlists").ToList();
    }

    internal async Task<TidalMixes?> TidalMixesAsync()
    {
        if (TidalNeedsRelink) return null;
        var daily = TidalMixRefsAsync("userDailyMixes");
        var discovery = TidalMixRefsAsync("userDiscoveryMixes");
        var arrivals = TidalMixRefsAsync("userNewReleaseMixes");
        await Task.WhenAll(daily, discovery, arrivals).ConfigureAwait(false);
        if (daily.Result == null && discovery.Result == null && arrivals.Result == null) return null;
        var mixRefs = (daily.Result ?? []).Concat(discovery.Result ?? []).DistinctBy(r => r.Id).ToList();
        var arrivalRefs = (arrivals.Result ?? []).Where(r => mixRefs.All(m => m.Id != r.Id)).DistinctBy(r => r.Id).ToList();
        var mixes = TidalResolveAsync(mixRefs);
        var newArrivals = TidalResolveAsync(arrivalRefs);
        await Task.WhenAll(mixes, newArrivals).ConfigureAwait(false);
        return new TidalMixes(mixes.Result ?? [], newArrivals.Result ?? []);
    }

    private async Task<List<TidalItem>> TidalRelatedAsync(string path)
    {
        if (await TidalRefPageAsync(path, [("countryCode", TidalCountry)], null).ConfigureAwait(false) is not { } page) return [];
        return await TidalResolveAsync(page.Refs.Take(TidalRelatedMost).ToList()).ConfigureAwait(false) ?? [];
    }
}
