using KnowledgeNetwork.Orchestration.Runs;

namespace KnowledgeNetwork.Orchestration.Tests.Runs;

/// <summary>A member of <see cref="DelegatingStepCommits"/> that a stand-in does not change still reaches the commits it wraps.</summary>
public sealed class IStepCommitsTests
{
    [Fact]
    public async Task HeadAsync_NotOverridden_PassesToInner()
    {
        var inner = new RecordingCommits();
        var commits = new PassThrough(inner);

        Assert.Equal("HEAD", await commits.HeadAsync("somewhere"));
        Assert.True(inner.Headed);
    }

    private sealed class PassThrough(IStepCommits inner) : DelegatingStepCommits(inner);

    private sealed class RecordingCommits() : DelegatingStepCommits(new PretendCommits())
    {
        public bool Headed { get; private set; }

        public override Task<string> HeadAsync(string directory, CancellationToken cancellationToken = default)
        {
            Headed = true;

            return Task.FromResult("HEAD");
        }
    }
}
