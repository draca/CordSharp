using CordSharp.Voice.Dave.Mls;

namespace CordSharp.Tests.Dave;

/// <summary>Expected values follow the RFC 9420 Appendix C array-based tree layout.</summary>
public class TreeMathTests
{
    [Theory]
    [InlineData(0u, 0u)]
    [InlineData(1u, 1u)]
    [InlineData(2u, 3u)]
    [InlineData(5u, 9u)]
    [InlineData(8u, 15u)]
    public void NodeWidth(uint leaves, uint width)
    {
        Assert.Equal(width, TreeMath.NodeWidth(leaves));
    }

    [Theory]
    [InlineData(1u, 1u)]
    [InlineData(3u, 4u)]
    [InlineData(4u, 4u)]
    [InlineData(5u, 8u)]
    public void FullLeafCount(uint n, uint expected)
    {
        Assert.Equal(expected, TreeMath.FullLeafCount(n));
    }

    [Theory]
    [InlineData(0u, 0u)]
    [InlineData(2u, 0u)]
    [InlineData(1u, 1u)]
    [InlineData(5u, 1u)]
    [InlineData(3u, 2u)]
    [InlineData(11u, 2u)]
    [InlineData(7u, 3u)]
    public void Level(uint node, uint level)
    {
        Assert.Equal(level, TreeMath.Level(node));
        Assert.Equal(level == 0, TreeMath.IsLeaf(node));
    }

    [Theory]
    [InlineData(1u, 0u)]
    [InlineData(2u, 1u)]
    [InlineData(3u, 3u)]
    [InlineData(4u, 3u)]
    [InlineData(5u, 7u)]
    [InlineData(8u, 7u)]
    public void Root(uint leaves, uint root)
    {
        Assert.Equal(root, TreeMath.Root(leaves));
    }

    [Theory]
    [InlineData(1u, 0u, 2u)]
    [InlineData(3u, 1u, 5u)]
    [InlineData(7u, 3u, 11u)]
    [InlineData(11u, 9u, 13u)]
    public void LeftRight(uint node, uint left, uint right)
    {
        Assert.Equal(left, TreeMath.Left(node));
        Assert.Equal(right, TreeMath.Right(node));
        Assert.Equal(node, TreeMath.Parent(left));
        Assert.Equal(node, TreeMath.Parent(right));
    }

    [Fact]
    public void LeafLeftRightAreIdentity()
    {
        Assert.Equal(4u, TreeMath.Left(4));
        Assert.Equal(4u, TreeMath.Right(4));
    }

    [Theory]
    [InlineData(0u, 2u)]
    [InlineData(2u, 0u)]
    [InlineData(1u, 5u)]
    [InlineData(3u, 11u)]
    [InlineData(12u, 14u)]
    public void Sibling(uint node, uint sibling)
    {
        Assert.Equal(sibling, TreeMath.Sibling(node));
    }

    [Fact]
    public void SiblingRejectsNonAncestor()
    {
        Assert.Throws<MlsException>(() => TreeMath.Sibling(0, 11));
    }

    [Fact]
    public void IsBelow()
    {
        Assert.True(TreeMath.IsBelow(0, 7));
        Assert.True(TreeMath.IsBelow(7, 7));
        Assert.True(TreeMath.IsBelow(4, 5));
        Assert.False(TreeMath.IsBelow(8, 3));
        Assert.False(TreeMath.IsBelow(7, 3));
    }

    [Fact]
    public void DirectPathAndCopathFullTree()
    {
        Assert.Equal([1u, 3u, 7u], TreeMath.DirectPath(0, 8));
        Assert.Equal([2u, 5u, 11u], TreeMath.Copath(0, 8));

        Assert.Equal([13u, 11u, 7u], TreeMath.DirectPath(14, 8));
        Assert.Equal([12u, 9u, 3u], TreeMath.Copath(14, 8));
    }

    [Fact]
    public void DirectPathOfRootIsEmpty()
    {
        Assert.Empty(TreeMath.DirectPath(7, 8));
        Assert.Empty(TreeMath.Copath(7, 8));
        Assert.Empty(TreeMath.DirectPath(0, 1));
    }

    [Fact]
    public void DirectPathRejectsNodeOutsideTree()
    {
        Assert.Throws<MlsException>(() => TreeMath.DirectPath(9, 5));
    }

    [Fact]
    public void DirectPathNonFullTree()
    {
        // 5 leaves: width 9, root 7; the last leaf (node 8) hangs directly off the root's right subtree
        Assert.Equal([9u, 11u, 7u], TreeMath.DirectPath(8, 5));
        Assert.Equal([1u, 3u, 7u], TreeMath.DirectPath(0, 5));
    }

    [Theory]
    [InlineData(0u, 0u, 0u)]
    [InlineData(0u, 1u, 1u)]
    [InlineData(2u, 3u, 5u)]
    [InlineData(0u, 3u, 3u)]
    [InlineData(1u, 2u, 3u)]
    [InlineData(0u, 4u, 7u)]
    [InlineData(3u, 7u, 7u)]
    [InlineData(4u, 7u, 11u)]
    public void Ancestor(uint leafA, uint leafB, uint ancestor)
    {
        Assert.Equal(ancestor, TreeMath.Ancestor(leafA, leafB));
        Assert.Equal(ancestor, TreeMath.Ancestor(leafB, leafA));
    }

    [Fact]
    public void AncestorIsOnBothDirectPaths()
    {
        const uint leaves = 8;
        for (uint a = 0; a < leaves; a++)
        {
            for (uint b = a + 1; b < leaves; b++)
            {
                uint anc = TreeMath.Ancestor(a, b);
                Assert.Contains(anc, TreeMath.DirectPath(2 * a, leaves));
                Assert.Contains(anc, TreeMath.DirectPath(2 * b, leaves));
            }
        }
    }
}
