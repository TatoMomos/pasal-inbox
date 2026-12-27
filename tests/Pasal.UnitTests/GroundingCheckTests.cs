using Pasal.Application.Ai;
using Pasal.Application.Catalog;

namespace Pasal.UnitTests;

public sealed class GroundingCheckTests
{
    // Ids are assigned by the database, so one entry of each kind keeps them unique here.
    private static readonly ShopKnowledge Shop = new([DemoCatalog.Products()[0]], [DemoCatalog.Faq()[0]]);
    private static readonly ChatLine[] Conversation = [new(true, "Mero phone 9800000000 ho")];

    [Theory]
    [InlineData("Kurta ko Rs 1500 ho", false)]
    [InlineData("Kurta ko Rs 1,500 ho", false)]
    [InlineData("कुर्ताको रु १५०० हो", false)]
    [InlineData("Hajur ko number 9800000000 ho?", false)]
    [InlineData("Dhanyabad!", false)]
    [InlineData("Kurta ko Rs 1200 matra", true)]
    [InlineData("कुर्ताको रु १२०० मात्र", true)]
    public void Prices_must_come_from_the_shop_or_the_conversation(string reply, bool needsCheck) =>
        Assert.Equal(needsCheck, GroundingCheck.Check(new DraftReply(reply, ["product-0"], true), Shop, Conversation).NeedsCheck);

    [Fact]
    public void Sources_are_shown_by_name_and_invented_ones_need_a_check()
    {
        var (sources, needsCheck) = GroundingCheck.Check(new DraftReply("Cha", ["product-0", "product-99"], true), Shop, Conversation);

        Assert.Equal(["Cotton Kurta"], sources);
        Assert.True(needsCheck);
    }

    [Fact]
    public void Unanswered_questions_need_a_check() =>
        Assert.True(GroundingCheck.Check(new DraftReply("Check garera bhanchhu", [], false), Shop, Conversation).NeedsCheck);
}
