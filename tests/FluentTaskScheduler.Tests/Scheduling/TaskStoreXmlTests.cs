using FluentTaskScheduler.Scheduling;

namespace FluentTaskScheduler.Tests.Scheduling;

/// <summary>What <see cref="TaskStore"/> takes off the text of a task file. What Task Scheduler says to the rest needs Windows.</summary>
public class TaskStoreXmlTests
{
    [Theory]
    [InlineData("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\r\n<Task/>", "\r\n<Task/>")]
    [InlineData("<?xml version='1.0'\n  encoding='UTF-16' ?><Task/>", "<Task/>")]
    [InlineData("<Task/>", "<Task/>")]
    [InlineData("<?xml-stylesheet href=\"task.xsl\"?><Task/>", "<?xml-stylesheet href=\"task.xsl\"?><Task/>")]
    [InlineData("<Task><Data><?xml version=\"1.0\"?></Data></Task>", "<Task><Data><?xml version=\"1.0\"?></Data></Task>")]
    [InlineData("<?xml version=\"1.0\"", "<?xml version=\"1.0\"")]
    [InlineData("", "")]
    public void TheXmlDeclaration_IsTakenOff_AndNothingElse(string xml, string expected) =>
        Assert.Equal(expected, TaskStore.WithoutDeclaration(xml));
}
