using FluentTaskScheduler.Scheduling;

namespace FluentTaskScheduler.Tests.Scheduling;

/// <summary>
/// The access list a task gets after a rename or a move, which registers it anew. FA is everything,
/// FR reading, FRFX reading and starting; BA are the administrators, SY is Windows itself.
/// </summary>
public class TaskAccessListTests
{
    private const string Anna = "S-1-5-21-1-2-3-1001";
    private const string FromTheFolder = "(A;ID;0x1f019f;;;BA)(A;ID;0x1f019f;;;SY)";

    [Theory]
    [InlineData($"D:AI(A;;FR;;;{Anna}){FromTheFolder}(A;ID;FA;;;{Anna})")]
    [InlineData("D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;FRFX;;;LS)")]
    public void ACopyWithTheSameRights_NeedsNoOthers(string list) => Assert.Null(TaskAccessList.Needed(list, copy: list));

    [Fact]
    public void WhatTheTaskAllowedInAddition_IsKept()
    {
        string original = $"D:AI(A;;FRFX;;;BU)(A;;FR;;;{Anna}){FromTheFolder}(A;ID;FA;;;BA)";
        string copy = $"D:AI(A;;FR;;;{Anna}){FromTheFolder}(A;ID;FA;;;BA)";

        Assert.Equal(original, TaskAccessList.Needed(original, copy));
    }

    /// <summary>The user who creates a task may do anything with it, which Windows notes as if it came from the folder.</summary>
    [Fact]
    public void ATaskAUserCreated_AndTheAppRenamedAsAdministrator_StaysTheUsersToChange()
    {
        string original = $"D:AI(A;;FR;;;{Anna}){FromTheFolder}(A;ID;FA;;;{Anna})";
        string copy = $"D:AI(A;;FR;;;{Anna}){FromTheFolder}(A;ID;FA;;;BA)";

        Assert.Equal($"D:AI(A;;FR;;;{Anna})(A;;FA;;;{Anna}){FromTheFolder}(A;ID;FA;;;BA)", TaskAccessList.Needed(original, copy));
    }

    [Fact]
    public void InAFolderWithRightsOfItsOwn_TheTaskHasThose_AndTheOnesItHadBefore()
    {
        string original = $"D:AI{FromTheFolder}(A;ID;FRFX;;;S-1-5-21-1-2-3-2001)";
        string copy = $"D:AI{FromTheFolder}(A;ID;FRFX;;;S-1-5-21-1-2-3-2002)";

        Assert.Equal($"D:AI(A;;FRFX;;;S-1-5-21-1-2-3-2001){FromTheFolder}(A;ID;FRFX;;;S-1-5-21-1-2-3-2002)", TaskAccessList.Needed(original, copy));
    }

    [Fact]
    public void ATaskThatGetsAnotherAccountWithItsName_StaysVisibleToBoth()
    {
        const string ben = "S-1-5-21-1-2-3-1002";
        string original = $"D:AI(A;;FRFX;;;BU)(A;;FR;;;{Anna}){FromTheFolder}";

        Assert.Equal($"D:AI(A;;FRFX;;;BU)(A;;FR;;;{Anna})(A;;FR;;;{ben}){FromTheFolder}", TaskAccessList.Needed(original, $"D:AI(A;;FR;;;{ben}){FromTheFolder}"));
    }

    [Theory]
    [InlineData("D:P(A;;FA;;;SY)(A;;FR;;;BA)")]
    [InlineData("D:PAI(D;;SD;;;WD)(A;;FA;;;WD)")]
    [InlineData("D:(D;;SD;;;WD)(A;;FA;;;WD)")]
    [InlineData("D:P")]
    public void AListThatWasSetAsAWhole_IsKeptAsItIs(string original) =>
        Assert.Equal(original, TaskAccessList.Needed(original, $"D:AI(A;;FR;;;{Anna}){FromTheFolder}(A;ID;FA;;;BA)"));

    [Fact]
    public void AnEntryWithACondition_IsOneEntry()
    {
        const string conditional = "(XA;;FRFX;;;BU;(@User.Department == \"IT\" && (Member_of {SID(BA)})))";

        Assert.Equal([conditional, "(A;ID;FA;;;BA)"], TaskAccessList.Entries($"D:AI{conditional}(A;ID;FA;;;BA)"));
    }
}
