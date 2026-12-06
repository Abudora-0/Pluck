using Pluck.Core.Transfers;

namespace Pluck.Core.Tests;

public class TransferPlanTests
{
    [Fact]
    public void A_move_to_another_folder_is_fine()
    {
        Assert.Equal(TransferProblem.None, TransferPlan.Check([@"C:\Users\me\Downloads\a.txt"], @"C:\Users\me\Documents", copy: false));
    }

    [Fact]
    public void Moving_into_the_folder_the_items_are_in_does_nothing()
    {
        string[] items = [@"C:\Work\a.txt", @"C:\Work\b.txt"];
        Assert.Equal(TransferProblem.AlreadyThere, TransferPlan.Check(items, @"C:\Work\", copy: false));
        Assert.Equal(TransferProblem.AlreadyThere, TransferPlan.Check(items, @"c:\work", copy: false));
    }

    [Fact]
    public void Copying_into_the_same_folder_makes_a_duplicate()
    {
        Assert.Equal(TransferProblem.None, TransferPlan.Check([@"C:\Work\a.txt"], @"C:\Work", copy: true));
    }

    [Theory]
    [InlineData(@"C:\Work\Reports", @"C:\Work\Reports")]
    [InlineData(@"C:\Work\Reports", @"C:\Work\Reports\2026")]
    [InlineData(@"C:\Work\Reports\", @"C:\Work\reports\2026\Q1")]
    public void A_folder_cannot_go_into_itself_or_below_itself(string item, string destination)
    {
        Assert.Equal(TransferProblem.InsideItself, TransferPlan.Check([item], destination, copy: false));
        Assert.Equal(TransferProblem.InsideItself, TransferPlan.Check([item], destination, copy: true));
    }

    [Fact]
    public void A_folder_whose_name_only_starts_the_same_is_not_inside()
    {
        Assert.Equal(TransferProblem.None, TransferPlan.Check([@"C:\Work\Reports"], @"C:\Work\Reports 2026", copy: false));
    }

    [Fact]
    public void A_move_leaves_out_what_is_already_there()
    {
        string[] items = [@"C:\Work\a.txt", @"C:\Other\b.txt"];
        Assert.Equal([@"C:\Other\b.txt"], TransferPlan.Remaining(items, @"C:\Work", copy: false));
        Assert.Equal(items, TransferPlan.Remaining(items, @"C:\Work", copy: true));
    }

    [Fact]
    public void Drive_roots_work()
    {
        Assert.Equal(TransferProblem.AlreadyThere, TransferPlan.Check([@"D:\a.txt"], @"D:\", copy: false));
        Assert.Equal(TransferProblem.None, TransferPlan.Check([@"D:\a.txt"], @"C:\", copy: false));
    }
}
