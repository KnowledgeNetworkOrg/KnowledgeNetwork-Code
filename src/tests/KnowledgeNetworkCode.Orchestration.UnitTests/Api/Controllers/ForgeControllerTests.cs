using KnowledgeNetworkCode.Api.Controllers;
using KnowledgeNetworkCode.Orchestration.GitHub;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Shouldly;

namespace KnowledgeNetworkCode.Orchestration.UnitTests.Api.Controllers;

/// <summary>Reading the signed-in GitHub login for the board.</summary>
public sealed class ForgeControllerTests
{
    [Fact]
    public async Task GetSignIn_LoginRead_AnswersIt()
    {
        var signIn = Substitute.For<IForgeSignIn>();
        signIn.LoginAsync(Arg.Any<CancellationToken>()).Returns("alice");
        var controller = new ForgeController(signIn, NullLogger<ForgeController>.Instance);

        var result = await controller.GetSignIn(CancellationToken.None);

        result.Result.ShouldBeOfType<OkObjectResult>().Value
            .ShouldBeOfType<ForgeController.SignInReply>().Login.ShouldBe("alice");
    }

    [Fact]
    public async Task GetSignIn_GitHubCannotBeRead_Answers502WithItsSentence()
    {
        var signIn = Substitute.For<IForgeSignIn>();
        signIn.LoginAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new GitHubCliException("gh is not signed in"));
        var controller = new ForgeController(signIn, NullLogger<ForgeController>.Instance);

        var result = await controller.GetSignIn(CancellationToken.None);

        var answer = result.Result.ShouldBeOfType<ObjectResult>();

        answer.StatusCode.ShouldBe(502);
        answer.Value!.GetType().GetProperty("error")!.GetValue(answer.Value)
            .ShouldBe("The tool could not read your GitHub login.");
    }
}
