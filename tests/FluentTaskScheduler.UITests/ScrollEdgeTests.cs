using System.Drawing;

namespace FluentTaskScheduler.UITests;

/// <summary>What <see cref="AccessibilityScan"/> takes for an element that the edge of a scroll view cuts off.</summary>
public sealed class ScrollEdgeTests
{
    private static readonly Rectangle View = Rectangle.FromLTRB(200, 96, 800, 576);

    [Theory]
    [InlineData("[l=206,t=96,r=212,b=99]", 50, nameof(ScrollEdge.Top))] // the bullet that made the ARM64 build fail
    [InlineData("[l=206,t=573,r=212,b=576]", 50, nameof(ScrollEdge.Bottom))]
    [InlineData("[l=206,t=300,r=212,b=303]", 50, nameof(ScrollEdge.None))] // whole, and really that small
    [InlineData("[l=206,t=96,r=212,b=99]", 0, nameof(ScrollEdge.None))] // nothing above it to be cut off by
    [InlineData("[l=206,t=573,r=212,b=576]", 100, nameof(ScrollEdge.None))]
    public void AnElementIsCutOff_OnlyWhereTheContentGoesOn(string place, double scrollPercent, string edge)
    {
        Rectangle shows = AccessibilityViolation.PlaceIn(place)!.Value;

        Assert.Equal(edge, AccessibilityScan.EdgeAcross(shows, View, scrollPercent).ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("no place")]
    public void AnElementWithoutAPlace_HasNone(string place) => Assert.Null(AccessibilityViolation.PlaceIn(place));
}
