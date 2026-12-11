using PoETradeSearch.Core.Trade;

namespace PoETradeSearch.Tests;

/// <summary>새 시즌 리그를 알아보고 자동으로 고를 리그를 정한다.</summary>
public class LeagueTrackerTests
{
    private static readonly string[] Poe2Now =
        ["Conquerors of Wraeclast", "HC Conquerors of Wraeclast", "Standard", "Hardcore"];

    [Fact]
    public void First_run_treats_the_season_league_as_new()
    {
        var newIds = LeagueTracker.FindNew(Poe2Now, known: null);
        Assert.Equal(["Conquerors of Wraeclast", "HC Conquerors of Wraeclast"], newIds);
        Assert.Equal("Conquerors of Wraeclast", LeagueTracker.PickNewLeague(newIds));
    }

    [Fact]
    public void Known_leagues_are_not_new()
    {
        Assert.Empty(LeagueTracker.FindNew(Poe2Now, Poe2Now));
        Assert.Empty(LeagueTracker.FindNew(["Standard", "Hardcore"], known: null));
    }

    [Fact]
    public void Season_start_after_standard_only()
    {
        var newIds = LeagueTracker.FindNew(Poe2Now, ["Standard", "Hardcore"]);
        Assert.Equal("Conquerors of Wraeclast", LeagueTracker.PickNewLeague(newIds));
    }

    [Fact]
    public void Hardcore_or_ruthless_alone_is_not_picked()
    {
        Assert.Null(LeagueTracker.PickNewLeague(["HC Covens", "Ruthless Covens", "Hardcore Covens"]));
        // 카카오 PoE1 목록은 같은 리그가 렐름마다 되풀이된다
        var newIds = LeagueTracker.FindNew(["Covens", "Hardcore Covens", "Covens", "Standard"], known: null);
        Assert.Equal(["Covens", "Hardcore Covens"], newIds);
    }
}
