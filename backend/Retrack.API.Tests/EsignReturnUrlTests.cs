using Retrack.API.Services.ESign;
using Xunit;
namespace Retrack.API.Tests;

/// <summary>Địa chỉ DocuSign đưa người ký quay lại: chủ kho phải được đưa về đúng kho của hợp đồng/thỏa thuận (chủ kho có thể có nhiều kho).</summary>
public sealed class EsignReturnUrlTests
{
    private static readonly Guid Depot = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Lot = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly Guid Record = Guid.Parse("33333333-3333-3333-3333-333333333333");

    [Fact]
    public void Depot_owner_returns_to_the_partnership_tab_of_the_contract_depot() =>
        Assert.Equal(
            "https://app.example/depot/partners?tab=requests&depotId=11111111-1111-1111-1111-111111111111&esign=return&partnership=33333333-3333-3333-3333-333333333333",
            EsignReturnUrls.Partnership("https://app.example", factory: false, Record, Depot));

    [Fact]
    public void Factory_returns_to_its_own_page_without_any_depot() =>
        Assert.Equal(
            "https://app.example/factory/?esign=return&partnership=33333333-3333-3333-3333-333333333333",
            EsignReturnUrls.Partnership("https://app.example", factory: true, Record, Depot));

    [Fact]
    public void Depot_owner_returns_to_the_purchases_of_the_agreement_depot() =>
        Assert.Equal(
            "https://app.example/depot/liquidations?view=PURCHASES&campaignId=22222222-2222-2222-2222-222222222222&depotId=11111111-1111-1111-1111-111111111111&esign=return&agreement=33333333-3333-3333-3333-333333333333",
            EsignReturnUrls.Liquidation("https://app.example", seller: false, Lot, Record, Depot));

    [Fact]
    public void Seller_returns_to_the_lot_without_any_depot() =>
        Assert.Equal(
            "https://app.example/seller/liquidations/v2/22222222-2222-2222-2222-222222222222?esign=return&agreement=33333333-3333-3333-3333-333333333333",
            EsignReturnUrls.Liquidation("https://app.example", seller: true, Lot, Record, Depot));

    [Theory]
    [InlineData("https://app.example/")]
    [InlineData("https://app.example")]
    public void Trailing_slash_of_the_frontend_url_is_ignored(string frontend) =>
        Assert.StartsWith("https://app.example/depot/partners?", EsignReturnUrls.Partnership(frontend, false, Record, Depot));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Missing_frontend_url_falls_back_to_local_development(string? frontend) =>
        Assert.StartsWith("http://localhost:5173/depot/liquidations?", EsignReturnUrls.Liquidation(frontend, false, Lot, Record, Depot));
}
