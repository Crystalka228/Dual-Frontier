using DualFrontier.Governance;
using AwesomeAssertions;
using Xunit;

namespace DualFrontier.Governance.Tests;

/// <summary>The fragment a heading gets, by GitHub's rule.</summary>
public sealed class MarkdownProseTests
{
    [Theory]
    [InlineData("Change history", "change-history")]
    [InlineData("7.2 G-LINK (D1)", "72-g-link-d1")]
    [InlineData("3. The `RouteFault` policy: what, where?", "3-the-routefault-policy-what-where")]
    [InlineData("`List<T>` and `[a](b)`", "listt-and-ab")]
    [InlineData("`__init__` and last_modified", "__init__-and-last_modified")]
    [InlineData("**Bold**, _leaning_ and ~struck~", "bold-leaning-and-struck")]
    [InlineData("See [the `list`](x.md) now", "see-the-list-now")]
    [InlineData("Badge ![b](b.svg) after", "badge--after")]
    [InlineData("A <sub>low</sub> word &amp; more", "a-low-word--more")]
    [InlineData("A \u2014 B -- C", "a--b----c")]
    [InlineData("\u00a74 \u2014 Rules (1\u20135)", "4--rules-15")]
    [InlineData("\u041a-L3.1 -- \u041c\u043e\u0441\u0442 \u0445\u0440\u0430\u043d\u0435\u043d\u0438\u044f", "\u043a-l31----\u043c\u043e\u0441\u0442-\u0445\u0440\u0430\u043d\u0435\u043d\u0438\u044f")]
    [InlineData("\u00ab\u0431\u044b\u043b\u043e \u2192 \u0441\u0442\u0430\u043b\u043e\u00bb", "\u0431\u044b\u043b\u043e--\u0441\u0442\u0430\u043b\u043e")]
    public void Slug(string heading, string slug)
    {
        MarkdownProse.Slug(heading).Should().Be(slug);
    }

    [Fact]
    public void Anchors_NumberARepeat_AndStepOverANumberAlreadyTaken()
    {
        MarkdownProse prose = MarkdownProse.Read("# A\n\n## A-1\n\n## A\n\n## A\n", frontmatterAtEnd: false);

        prose.Anchors.Should().BeEquivalentTo("a", "a-1", "a-2", "a-3");
    }
}
