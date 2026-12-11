using DeadlockScout.Core.Builds;
using DeadlockScout.Core.Models;

namespace DeadlockScout.Tests.Core;

/// <summary>Made-up ability ids (1-4) and win counts.</summary>
public class AbilityOrderCheckTests
{
    private static AbilityOrderStat O(long[] ids, int matches, int wins) => new(ids, Array.Empty<double>(), matches, wins);
    private static readonly long[] OneFirst = { 1, 2, 3, 4, 1, 1, 1, 2, 2, 2 };
    private static readonly long[] TwoFirst = { 1, 2, 3, 4, 2, 2, 2, 1, 1, 1 };
    private static readonly long[] TwoFirstOther = { 2, 1, 4, 3, 2, 2, 2, 1, 1 };

    [Fact]
    public void The_ability_maxed_first_is_the_first_to_reach_four_points()
    {
        Assert.Equal(1, AbilityOrderCheck.MaxedFirst(OneFirst));
        Assert.Equal(2, AbilityOrderCheck.MaxedFirst(TwoFirst));
        Assert.Null(AbilityOrderCheck.MaxedFirst(new long[] { 1, 2, 1, 2, 1, 2 })); // nothing maxed: a short game
    }

    [Fact]
    public void The_ranks_orders_pool_by_the_ability_maxed_first()
    {
        var records = AbilityOrderCheck.ByMaxedFirst(new[] { O(OneFirst, 800, 392), O(TwoFirst, 900, 486), O(TwoFirstOther, 300, 150), O(new long[] { 1, 2 }, 50, 30) });
        Assert.Equal(new[] { new MaxFirstRecord(2, 1200, 636), new MaxFirstRecord(1, 800, 392) }, records);
    }

    [Fact]
    public void It_speaks_only_when_the_ranks_best_choice_beats_yours_by_three_points()
    {
        var orders = new[] { O(OneFirst, 800, 392), O(TwoFirst, 1200, 648) }; // maxing 1 first: 49%; 2 first: 54%
        var v = AbilityOrderCheck.Check(OneFirst, orders)!;
        Assert.Equal((1L, 2L), (v.MaxedFirst, v.BestFirst));
        Assert.Equal(0.54, v.Best.WinRate, 6);
        Assert.Equal(0.49, v.Yours!.WinRate, 6);
        Assert.Null(AbilityOrderCheck.Check(TwoFirst, orders));                                     // already the best
        Assert.Null(AbilityOrderCheck.Check(OneFirst, new[] { O(OneFirst, 800, 408), O(TwoFirst, 1200, 636) })); // 51% vs 53%: under 3 points
        Assert.Null(AbilityOrderCheck.Check(new long[] { 1, 2, 3 }, orders));                       // nothing maxed
        Assert.Null(AbilityOrderCheck.Check(OneFirst, new[] { O(OneFirst, 80, 30), O(TwoFirst, 90, 60) })); // too few games to compare
        // A choice too rare at the rank: compared with 50%.
        var rare = AbilityOrderCheck.Check(new long[] { 3, 3, 3, 3 }, orders)!;
        Assert.Null(rare.Yours);
        Assert.Equal(0.04, rare.Gap, 6);
    }
}
