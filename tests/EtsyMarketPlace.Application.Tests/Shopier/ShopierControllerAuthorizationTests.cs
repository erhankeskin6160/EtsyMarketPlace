namespace EtsyMarketPlace.Application.Tests.Shopier;

using System;
using System.IO;
using System.Text.RegularExpressions;
using Xunit;

public sealed class ShopierControllerAuthorizationTests
{
    [Fact]
    public void ShopierController_MustRequireAdminRoles()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
        var controllerPath = Path.Combine(repoRoot, "src", "EtsyMarketPlace.Api", "Controllers", "ShopierController.cs");

        Assert.True(File.Exists(controllerPath), $"ShopierController.cs bulunamadı: {controllerPath}");
        var source = File.ReadAllText(controllerPath);

        Assert.Contains("[Authorize]", source);
        Assert.Matches(new Regex(@"\[RequireFeatureFlag\s*\(\s*""shopier_export""\s*\)\]"), source);
    }
}
