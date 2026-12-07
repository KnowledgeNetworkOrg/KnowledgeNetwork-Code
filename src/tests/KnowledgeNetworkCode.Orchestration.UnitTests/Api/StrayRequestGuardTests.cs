using KnowledgeNetworkCode.Api;
using KnowledgeNetworkCode.Orchestration.Startup;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api;

public sealed class StrayRequestGuardTests
{
    private const string Refusal = "This address answers only this computer's own page and programs.";

    [Theory]
    [InlineData("localhost:5000")]
    [InlineData("LOCALHOST:5000")]
    [InlineData("127.0.0.1:5000")]
    [InlineData("[::1]:5000")]
    [InlineData("[::1]")]
    [InlineData("localhost")]
    public void WhyRefused_HostIsThisComputer_Passes(string host)
    {
        StrayRequestGuard.WhyRefused("http", host, null, null, []).ShouldBeNull();
    }

    [Theory]
    [InlineData("evil.example:5000")]
    [InlineData("localhost.evil.example")]
    [InlineData("192.168.1.20:5000")]
    [InlineData("localhost:abc")]
    [InlineData("localhost:80@evil.example")]
    [InlineData("")]
    [InlineData(null)]
    public void WhyRefused_HostIsAnotherName_Refuses(string? host)
    {
        StrayRequestGuard.WhyRefused("http", host, null, null, [])
            .ShouldNotBeNull()
            .ShouldContain("not to this computer");
    }

    [Theory]
    [InlineData("http://localhost:5000")]
    public void WhyRefused_OriginIsTheAddressAsked_Passes(string origin)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", origin, null, []).ShouldBeNull();
    }

    [Theory]
    [InlineData("http://localhost:5173")]
    [InlineData("http://localhost:5173/")]
    [InlineData("HTTP://LOCALHOST:5173")]
    public void WhyRefused_OriginIsAKnownPageAddress_Passes(string origin)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", origin, null, ["http://localhost:5173"])
            .ShouldBeNull();
    }

    [Theory]
    [InlineData("https://evil.example")]
    [InlineData("http://localhost:3000")]
    [InlineData("null")]
    public void WhyRefused_OriginIsAnotherPage_Refuses(string origin)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", origin, null, ["http://localhost:5173"])
            .ShouldNotBeNull()
            .ShouldContain("not from the tool's own page");
    }

    [Theory]
    [InlineData("same-site")]
    [InlineData("cross-site")]
    public void WhyRefused_AllowedOriginWithSameSiteHeader_Passes(string fetchSite)
    {
        StrayRequestGuard.WhyRefused(
                "http",
                "localhost:5000",
                "http://localhost:5173",
                fetchSite,
                ["http://localhost:5173"])
            .ShouldBeNull();
    }

    [Theory]
    [InlineData("same-origin")]
    [InlineData("none")]
    public void WhyRefused_NoOriginAndFetchSiteSameOriginOrNone_Passes(string fetchSite)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", null, fetchSite, []).ShouldBeNull();
    }

    [Theory]
    [InlineData("same-site")]
    [InlineData("cross-site")]
    public void WhyRefused_NoOriginAndFetchSiteSameSiteOrCrossSite_Refuses(string fetchSite)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", null, fetchSite, [])
            .ShouldNotBeNull()
            .ShouldContain("another page");
    }

    [Theory]
    [InlineData("weird-value")]
    public void WhyRefused_NoOriginAndUnknownFetchSite_Refuses(string fetchSite)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", null, fetchSite, [])
            .ShouldNotBeNull()
            .ShouldContain("another page");
    }

    [Theory]
    [InlineData("", "", null)]
    [InlineData(null, "", null)]
    [InlineData("", null, null)]
    [InlineData("", "cross-site", "another page")]
    [InlineData("https://evil.example", "", "not from the tool's own page")]
    public void WhyRefused_EmptyOriginAndFetchSite_CountAsAbsent(
        string? origin, string? fetchSite, string? refusal)
    {
        var reason = StrayRequestGuard.WhyRefused("http", "localhost:5000", origin, fetchSite, []);

        if (refusal is null)
        {
            reason.ShouldBeNull();
        }
        else
        {
            reason.ShouldNotBeNull().ShouldContain(refusal);
        }
    }

    [Theory]
    [InlineData("SAME-ORIGIN")]
    [InlineData("None")]
    public void WhyRefused_FetchSiteInCapitals_ReadsItTheSame(string fetchSite)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", null, fetchSite, []).ShouldBeNull();
    }

    [Theory]
    [InlineData(null, null)]
    public void WhyRefused_NeitherHeader_Passes(string? origin, string? fetchSite)
    {
        StrayRequestGuard.WhyRefused("http", "localhost:5000", origin, fetchSite, []).ShouldBeNull();
    }

    [Theory]
    [InlineData("evil.example")]
    public void WhyRefused_AnotherHostWithAnAllowedOrigin_Refuses(string host)
    {
        StrayRequestGuard.WhyRefused("http", host, "http://localhost:5173", null, ["http://localhost:5173"])
            .ShouldNotBeNull()
            .ShouldContain("not to this computer");
    }

    [Fact]
    public async Task InvokeAsync_AllowedRequest_CallsTheNextMiddleware()
    {
        var called = 0;
        var context = Request("localhost:5000", null, null);
        var guard = Guard(_ =>
        {
            called++;
            return Task.CompletedTask;
        });

        await guard.InvokeAsync(context);

        called.ShouldBe(1);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task InvokeAsync_RefusedRequest_Answers403AndDoesNotCallTheNextMiddleware()
    {
        var called = 0;
        var context = Request("evil.example:5000", null, null);
        var guard = Guard(_ =>
        {
            called++;
            return Task.CompletedTask;
        });

        await guard.InvokeAsync(context);

        called.ShouldBe(0);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status403Forbidden);
        context.Response.ContentType.ShouldBe("text/plain; charset=utf-8");
        (await BodyAsync(context)).ShouldBe(Refusal);
    }

    [Fact]
    public async Task InvokeAsync_OriginInFrontendDevOrigins_Passes()
    {
        var called = 0;
        var context = Request("localhost:5000", "http://localhost:5173", null);
        var guard = Guard(
            _ =>
            {
                called++;
                return Task.CompletedTask;
            },
            devOrigins: ["http://localhost:5173"]);

        await guard.InvokeAsync(context);

        called.ShouldBe(1);
    }

    [Fact]
    public async Task InvokeAsync_OriginOfThePageUrl_Passes()
    {
        var called = 0;
        var context = Request("localhost:5000", "http://localhost:6000/", null);
        var guard = Guard(
            _ =>
            {
                called++;
                return Task.CompletedTask;
            },
            new FixedOptions<StartupOptions>(new StartupOptions { PageUrl = "http://localhost:6000" }));

        await guard.InvokeAsync(context);

        called.ShouldBe(1);
    }

    [Fact]
    public async Task InvokeAsync_DevOriginIsNotAnAbsoluteAddress_IsLeftOut()
    {
        var called = 0;
        var context = Request("localhost:5000", "not-an-address", null);
        var guard = Guard(
            _ =>
            {
                called++;
                return Task.CompletedTask;
            },
            devOrigins: ["not-an-address"]);

        await guard.InvokeAsync(context);

        called.ShouldBe(0);
        context.Response.StatusCode.ShouldBe(StatusCodes.Status403Forbidden);
    }

    [Fact]
    public async Task InvokeAsync_PageUrlChangesBetweenCalls_UsesTheNewOne()
    {
        var startup = new FixedOptions<StartupOptions>(new StartupOptions { PageUrl = "http://localhost:6000" });
        var guard = Guard(_ => Task.CompletedTask, startup);
        var before = Request("localhost:5000", "http://localhost:7000", null);
        var after = Request("localhost:5000", "http://localhost:7000", null);

        await guard.InvokeAsync(before);

        before.Response.StatusCode.ShouldBe(StatusCodes.Status403Forbidden);

        startup.Set(new StartupOptions { PageUrl = "http://localhost:7000" });

        await guard.InvokeAsync(after);

        after.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
    }

    [Fact]
    public async Task InvokeAsync_RefusedRequest_LogsTheHeadersAtWarning()
    {
        var logger = new RecordingLogger<StrayRequestGuard>();
        var context = Request("evil.example:5000", "https://evil.example", "cross-site");
        var guard = Guard(_ => Task.CompletedTask, logger: logger);

        await guard.InvokeAsync(context);

        var warning = logger.Entries.ShouldHaveSingleItem();
        warning.Level.ShouldBe(LogLevel.Warning);
        warning.Message.ShouldContain("evil.example:5000");
        warning.Message.ShouldContain("https://evil.example");
        warning.Message.ShouldContain("cross-site");
    }

    private static DefaultHttpContext Request(string host, string? origin, string? fetchSite)
    {
        var context = new DefaultHttpContext
        {
            Response = { Body = new MemoryStream() },
        };

        context.Request.Scheme = "http";
        context.Request.Host = new HostString(host);
        context.Request.Method = "GET";
        context.Request.Path = "/api/runs/queue";

        if (origin is not null)
        {
            context.Request.Headers.Origin = origin;
        }

        if (fetchSite is not null)
        {
            context.Request.Headers["Sec-Fetch-Site"] = fetchSite;
        }

        return context;
    }

    private static async Task<string> BodyAsync(HttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body, leaveOpen: true);

        return await reader.ReadToEndAsync();
    }

    private static StrayRequestGuard Guard(
        RequestDelegate next,
        IOptionsMonitor<StartupOptions>? startup = null,
        RecordingLogger<StrayRequestGuard>? logger = null,
        params string[] devOrigins)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(devOrigins.Select((origin, index) =>
                new KeyValuePair<string, string?>($"Frontend:DevOrigins:{index}", origin)))
            .Build();

        return new StrayRequestGuard(
            next,
            configuration,
            startup ?? new FixedOptions<StartupOptions>(new StartupOptions()),
            logger ?? new RecordingLogger<StrayRequestGuard>());
    }
}
