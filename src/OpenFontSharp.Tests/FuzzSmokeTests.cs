using OpenFontSharp.Tests.Subsetting;

namespace OpenFontSharp.Tests;

public class FuzzSmokeTests
{
    [Theory]
    [InlineData("original", new byte[] { 1, 2, 3, 4 })]
    [InlineData("truncate-half", new byte[] { 1, 2 })]
    [InlineData("truncate-tail", new byte[] { 1, 2, 3 })]
    [InlineData("flip-header", new byte[] { 129, 2, 3, 4 })]
    [InlineData("flip-middle", new byte[] { 1, 2, 131, 4 })]
    public void MutationsAreDeterministicAndDoNotModifySeed(string mutation, byte[] expected)
    {
        byte[] source = [1, 2, 3, 4];

        Assert.Equal(expected, Worker.Mutate(source, mutation));
        Assert.Equal(expected, Worker.Mutate(source, mutation));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, source);
    }

    [Theory]
    [InlineData(true, 137, true)]
    [InlineData(true, 0, true)]
    [InlineData(false, 137, true)]
    [InlineData(false, 139, false)]
    [InlineData(false, 1, false)]
    public void MemoryControlAcceptsDockerFlagOrSigKill(bool dockerOomKilled, int exitCode, bool expected)
    {
        Assert.Equal(expected, Supervisor.MemoryControlDetected(dockerOomKilled, exitCode));
    }

    [Fact]
    public void UnknownMutationIsRejected()
    {
        Assert.Throws<ArgumentException>(() => Worker.Mutate([1], "unknown"));
    }

    [Fact]
    public void OnlyDocumentedExceptionsOnMutationsAreExpected()
    {
        Assert.True(Worker.IsExpected(new InvalidDataException(), false));
        Assert.True(Worker.IsExpected(new NotSupportedException(), false));
        Assert.True(Worker.IsExpected(new OpenFontNotSupportedException(), false));
        Assert.False(Worker.IsExpected(new InvalidDataException(), true));
        Assert.False(Worker.IsExpected(new IndexOutOfRangeException(), false));
        Assert.False(Worker.IsExpected(new OutOfMemoryException(), false));
    }

    [Theory]
    [InlineData("composite-cycle")]
    [InlineData("sfnt-offset-overflow")]
    [InlineData("sfnt-length-overflow")]
    public void StructuredMutationsProduceRejectedRobotoInputs(string mutation)
    {
        byte[] source = FontFiles.Bytes(FontFiles.RobotoRegular);
        byte[] changed = Worker.Mutate(source, mutation);

        Assert.False(source.SequenceEqual(changed));
        Assert.NotNull(FontFiles.Load(source));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(changed));
    }

    [Fact]
    public void CffMoveWithInvalidOperandsIsRejectedInEveryConfiguration()
    {
        byte[] source = FontFiles.Bytes(FontFiles.GreatVibes);
        byte[] changed = Worker.Mutate(source, "flip-middle");

        Assert.NotNull(FontFiles.Load(source));
        Assert.Throws<InvalidDataException>(() => FontFiles.Load(changed).UpdateAllCffGlyphBounds());
    }
}
