using PrintingTools.Core;
using Xunit;

namespace PrintingTools.Core.Tests;

public class PrintSessionBuilderTests
{
    [Fact]
    public void ApplyOptionsToTicket_PopulatesExtensionsAndDuplex()
    {
        var builder = new PrintSessionBuilder();
        builder.AddContent(new StubContent(100, 100));
        builder.ConfigureOptions(options =>
        {
            options.LayoutKind = PrintLayoutKind.Booklet;
            options.BookletBindLongEdge = false;
        });

        var session = builder.Build("Booklet Test");

        Assert.Equal(DuplexingMode.TwoSidedShortEdge, session.Ticket.Duplex);
        Assert.Equal("Booklet", session.Ticket.Extensions["layout.kind"]);
        Assert.Equal("0", session.Ticket.Extensions["layout.booklet.bindLongEdge"]);
    }

    [Fact]
    public void ApplyOptionsToTicket_NUpMetadata()
    {
        var builder = new PrintSessionBuilder();
        builder.AddContent(new StubContent(100, 100));
        builder.ConfigureOptions(options =>
        {
            options.LayoutKind = PrintLayoutKind.NUp;
            options.NUpRows = 2;
            options.NUpColumns = 3;
            options.NUpOrder = NUpPageOrder.TopToBottomLeftToRight;
        });

        var session = builder.Build("NUp Test");

        Assert.Equal("NUp", session.Ticket.Extensions["layout.kind"]);
        Assert.Equal("2", session.Ticket.Extensions["layout.nup.rows"]);
        Assert.Equal("3", session.Ticket.Extensions["layout.nup.columns"]);
        Assert.Equal(NUpPageOrder.TopToBottomLeftToRight.ToString(), session.Ticket.Extensions["layout.nup.order"]);
    }

    [Fact]
    public void ApplyOptionsToTicket_PosterMetadataMatchesTheSheetsProduced()
    {
        var builder = new PrintSessionBuilder();
        builder.AddContent(new StubContent(100, 100));
        builder.ConfigureOptions(options =>
        {
            options.LayoutKind = PrintLayoutKind.Poster;
            options.PosterTileCount = 6;
        });

        var session = builder.Build("Poster Test");
        var metadata = LayoutMetadata.FromTicket(session.Ticket);

        Assert.Equal((2, 2), (metadata.PosterRows, metadata.PosterColumns));
        Assert.Equal("4", session.Ticket.Extensions["layout.poster.tileCount"]);
        Assert.Equal(4, Pagination.PrintPaginationUtilities.ApplyAdvancedLayout(session.Paginate(), session.Options).Count);
    }
}
