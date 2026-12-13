using System.Collections.Generic;

namespace CordSharp.Voice.Dave.Mls
{
    /// <summary>Array-based left-balanced binary tree math (RFC 9420 Appendix C), ported from mlspp.</summary>
    internal static class TreeMath
    {
        public static uint NodeWidth(uint leafCount)
        {
            return leafCount == 0 ? 0 : 2 * (leafCount - 1) + 1;
        }

        public static uint FullLeafCount(uint n)
        {
            uint w = 1;
            while (w < n)
            {
                w <<= 1;
            }

            return w;
        }

        private static uint Log2(uint x)
        {
            if (x == 0)
            {
                return 0;
            }

            uint k = 0;
            while (x >> (int)k > 0)
            {
                k++;
            }

            return k - 1;
        }

        public static uint Level(uint x)
        {
            if ((x & 1) == 0)
            {
                return 0;
            }

            uint k = 0;
            while (((x >> (int)k) & 1) == 1)
            {
                k++;
            }

            return k;
        }

        public static bool IsLeaf(uint x)
        {
            return x % 2 == 0;
        }

        public static uint Root(uint leafCount)
        {
            return (1u << (int)Log2(NodeWidth(leafCount))) - 1;
        }

        public static uint Left(uint x)
        {
            return IsLeaf(x) ? x : x ^ (1u << (int)(Level(x) - 1));
        }

        public static uint Right(uint x)
        {
            return IsLeaf(x) ? x : x ^ (3u << (int)(Level(x) - 1));
        }

        public static uint Parent(uint x)
        {
            int k = (int)Level(x);
            return (x | (1u << k)) & ~(1u << (k + 1));
        }

        public static bool IsBelow(uint x, uint y)
        {
            uint lx = Level(x);
            uint ly = Level(y);
            return lx <= ly && x >> (int)(ly + 1) == y >> (int)(ly + 1);
        }

        /// <summary>The child of <paramref name="ancestor" /> that does not contain <paramref name="x" />.</summary>
        public static uint Sibling(uint x, uint ancestor)
        {
            if (!IsBelow(x, ancestor))
            {
                throw new MlsException("Node is not below claimed ancestor");
            }

            uint l = Left(ancestor);
            uint r = Right(ancestor);
            return IsBelow(x, l) ? r : l;
        }

        public static uint Sibling(uint x)
        {
            return Sibling(x, Parent(x));
        }

        public static List<uint> DirectPath(uint x, uint leafCount)
        {
            if (x >= NodeWidth(leafCount))
            {
                throw new MlsException("Request for dirpath outside of tree");
            }

            List<uint> d = [];
            uint r = Root(leafCount);
            if (x == r)
            {
                return d;
            }

            uint p = Parent(x);
            while (p != r)
            {
                d.Add(p);
                p = Parent(p);
            }

            d.Add(p);
            return d;
        }

        public static List<uint> Copath(uint x, uint leafCount)
        {
            List<uint> d = DirectPath(x, leafCount);
            if (d.Count == 0)
            {
                return [];
            }

            d.Insert(0, x);
            d.RemoveAt(d.Count - 1);
            return d.ConvertAll(Sibling);
        }

        /// <summary>Lowest common ancestor of two leaves (by leaf index).</summary>
        public static uint Ancestor(uint leafA, uint leafB)
        {
            uint ln = 2 * leafA;
            uint rn = 2 * leafB;
            if (ln == rn)
            {
                return ln;
            }

            int k = 0;
            while (ln != rn)
            {
                ln >>= 1;
                rn >>= 1;
                k++;
            }

            uint prefix = ln << k;
            uint stop = 1u << (k - 1);
            return prefix + (stop - 1);
        }
    }
}
