using System.Collections.Generic;
using System.Linq;

namespace CordSharp.Voice.Dave.Mls
{
    /// <summary>The public ratchet tree (RFC 9420 §7), ported from mlspp's TreeKEMPublicKey.</summary>
    internal sealed class TreeKemPublicKey
    {
        private readonly Dictionary<uint, byte[]> _hashes = [];

        /// <summary>Node array; always exactly <c>NodeWidth(Size)</c> entries, null for blank nodes.</summary>
        private List<Node?> _nodes = [];

        /// <summary>Number of leaves (always a power of two, or zero).</summary>
        public uint Size { get; private set; }

        public TreeKemPublicKey Clone()
        {
            TreeKemPublicKey copy = new() { Size = Size };
            copy._nodes = _nodes.ConvertAll(n => n is null
                ? null
                : n.Parent is not null
                    ? new Node { Parent = n.Parent.Clone() }
                    : new Node { Leaf = n.Leaf });
            foreach ((uint k, byte[] v) in _hashes)
            {
                copy._hashes[k] = v;
            }

            return copy;
        }

        private Node? NodeAt(uint n)
        {
            if (n >= TreeMath.NodeWidth(Size))
            {
                throw new MlsException("Node index not in tree");
            }

            return n < _nodes.Count ? _nodes[(int)n] : null;
        }

        private void SetNode(uint n, Node? node)
        {
            if (n >= _nodes.Count)
            {
                throw new MlsException("Node index not in tree");
            }

            _nodes[(int)n] = node;
        }

        public bool HasLeaf(uint leaf)
        {
            return NodeAt(2 * leaf) is not null;
        }

        public LeafNode? GetLeaf(uint leaf)
        {
            return NodeAt(2 * leaf)?.Leaf;
        }

        public IEnumerable<(uint index, LeafNode leaf)> Leaves()
        {
            for (uint i = 0; i < Size; i++)
            {
                LeafNode? leaf = GetLeaf(i);
                if (leaf is not null)
                {
                    yield return (i, leaf);
                }
            }
        }

        public uint? Find(LeafNode leaf)
        {
            byte[] target = leaf.Marshal();
            foreach ((uint i, LeafNode node) in Leaves())
            {
                if (Bytes.Eq(node.Marshal(), target))
                {
                    return i;
                }
            }

            return null;
        }

        private bool EncryptionKeyExists(byte[] key, uint? except)
        {
            return Leaves().Any(l => l.index != except && Bytes.Eq(l.leaf.EncryptionKey, key));
        }

        private bool SignatureKeyExists(byte[] key, uint? except)
        {
            return Leaves().Any(l => l.index != except && Bytes.Eq(l.leaf.SignatureKey, key));
        }

        public uint AllocateLeaf()
        {
            uint index = 0;
            while (index < Size && NodeAt(2 * index) is not null)
            {
                index++;
            }

            if (index >= Size)
            {
                if (Size == 0)
                {
                    Size = 1;
                    _nodes = [null];
                }
                else
                {
                    Size *= 2;
                    int newWidth = 2 * _nodes.Count + 1;
                    while (_nodes.Count < newWidth)
                    {
                        _nodes.Add(null);
                    }
                }
            }

            return index;
        }

        public uint AddLeaf(LeafNode leaf)
        {
            if (EncryptionKeyExists(leaf.EncryptionKey, null))
            {
                throw new MlsException("Duplicate encryption key");
            }

            if (SignatureKeyExists(leaf.SignatureKey, null))
            {
                throw new MlsException("Duplicate signature key");
            }

            uint index = AllocateLeaf();
            SetNode(2 * index, new Node { Leaf = leaf });

            foreach (uint n in TreeMath.DirectPath(2 * index, Size))
            {
                Node? node = NodeAt(n);
                if (node is null)
                {
                    continue;
                }

                List<uint> unmerged = node.Parent!.UnmergedLeaves;
                int insertAt = unmerged.FindIndex(x => x > index);
                unmerged.Insert(insertAt < 0 ? unmerged.Count : insertAt, index);
            }

            _hashes.Clear();
            return index;
        }

        public void UpdateLeaf(uint index, LeafNode leaf)
        {
            if (EncryptionKeyExists(leaf.EncryptionKey, null))
            {
                throw new MlsException("Duplicate encryption key");
            }

            if (SignatureKeyExists(leaf.SignatureKey, index))
            {
                throw new MlsException("Duplicate signature key");
            }

            BlankPath(index);
            SetNode(2 * index, new Node { Leaf = leaf });
            _hashes.Clear();
        }

        public void BlankPath(uint index)
        {
            if (_nodes.Count == 0)
            {
                return;
            }

            uint ni = 2 * index;
            SetNode(ni, null);
            foreach (uint n in TreeMath.DirectPath(ni, Size))
            {
                SetNode(n, null);
            }

            _hashes.Clear();
        }

        public void Truncate()
        {
            if (Size == 0)
            {
                return;
            }

            uint index = Size - 1;
            for (; index > 0; index--)
            {
                if (NodeAt(2 * index) is not null)
                {
                    break;
                }
            }

            _hashes.Clear();

            if (NodeAt(2 * index) is null)
            {
                // mlspp clears the node array but keeps the size
                for (int i = 0; i < _nodes.Count; i++)
                {
                    _nodes[i] = null;
                }

                return;
            }

            while (Size / 2 > index)
            {
                _nodes.RemoveRange(_nodes.Count / 2, _nodes.Count - _nodes.Count / 2);
                Size /= 2;
            }
        }

        public List<uint> Resolve(uint index)
        {
            Node? node = NodeAt(index);
            if (node is not null)
            {
                List<uint> res = [index];
                if (node.Parent is not null)
                {
                    res.AddRange(node.Parent.UnmergedLeaves.Select(l => 2 * l));
                }

                return res;
            }

            if (TreeMath.IsLeaf(index))
            {
                return [];
            }

            List<uint> left = Resolve(TreeMath.Left(index));
            left.AddRange(Resolve(TreeMath.Right(index)));
            return left;
        }

        /// <summary>The filtered direct path of a node: (parent, resolution of copath child) pairs.</summary>
        public List<(uint node, List<uint> resolution)> FilteredDirectPath(uint index)
        {
            List<(uint, List<uint>)> fdp = [];
            foreach (uint n in TreeMath.Copath(index, Size))
            {
                List<uint> res = Resolve(n);
                if (res.Count == 0)
                {
                    continue;
                }

                fdp.Add((TreeMath.Parent(n), res));
            }

            return fdp;
        }

        private static byte[] LeafHashInput(uint leafIndex, LeafNode? leaf)
        {
            return TlsWriter.Marshal(w =>
            {
                w.U8(1);
                w.U32(leafIndex);
                w.Optional(leaf, (x, l) => l.Write(x));
            });
        }

        private static byte[] ParentHashInputForTree(ParentNode? parent, byte[] left, byte[] right)
        {
            return TlsWriter.Marshal(w =>
            {
                w.U8(2);
                w.Optional(parent, (x, p) => p.Write(x));
                w.Opaque(left);
                w.Opaque(right);
            });
        }

        public byte[] TreeHash(uint index)
        {
            if (_hashes.TryGetValue(index, out byte[]? cached))
            {
                return cached;
            }

            Node? node = NodeAt(index);
            byte[] input = TreeMath.IsLeaf(index)
                ? LeafHashInput(index / 2, node?.Leaf)
                : ParentHashInputForTree(node?.Parent, TreeHash(TreeMath.Left(index)), TreeHash(TreeMath.Right(index)));

            byte[] hash = Suite.Hash(input);
            _hashes[index] = hash;
            return hash;
        }

        public byte[] RootHash()
        {
            if (Size == 0)
            {
                throw new MlsException("Root hash of empty tree");
            }

            return TreeHash(TreeMath.Root(Size));
        }

        private static byte[] ParentHashOf(byte[] publicKey, byte[] parentHash, byte[] siblingHash)
        {
            return Suite.Hash(TlsWriter.Marshal(w =>
            {
                w.Opaque(publicKey);
                w.Opaque(parentHash);
                w.Opaque(siblingHash);
            }));
        }

        private List<byte[]> ParentHashes(uint from, List<(uint node, List<uint> resolution)> fdp,
            List<UpdatePathNode> pathNodes)
        {
            if (fdp.Count == 0)
            {
                return [];
            }

            List<uint> dp = fdp.Select(x => x.node).ToList();
            uint last = dp[^1];
            dp.RemoveAt(dp.Count - 1);
            dp.Insert(0, 2 * from);

            if (dp.Count != pathNodes.Count)
            {
                throw new MlsException("Malformed UpdatePath");
            }

            byte[] lastHash = [];
            byte[][] ph = new byte[dp.Count][];
            for (int i = dp.Count - 1; i >= 0; i--)
            {
                uint n = dp[i];
                uint s = TreeMath.Sibling(n, last);
                lastHash = ParentHashOf(pathNodes[i].PublicKey, lastHash, TreeHash(s));
                ph[i] = lastHash;
                last = n;
            }

            return [..ph];
        }

        public void Merge(uint from, UpdatePath path)
        {
            UpdateLeaf(from, path.LeafNode);

            List<(uint node, List<uint> resolution)> dp = FilteredDirectPath(2 * from);
            if (dp.Count != path.Nodes.Count)
            {
                throw new MlsException("Malformed direct path");
            }

            List<byte[]> ph = ParentHashes(from, dp, path.Nodes);
            for (int i = 0; i < dp.Count; i++)
            {
                byte[] parentHash = i < dp.Count - 1 ? ph[i + 1] : [];
                SetNode(dp[i].node, new Node
                {
                    Parent = new ParentNode { PublicKey = path.Nodes[i].PublicKey, ParentHash = parentHash }
                });
            }

            _hashes.Clear();
        }

        public bool ParentHashValid(uint from, UpdatePath path)
        {
            List<(uint node, List<uint> resolution)> fdp = FilteredDirectPath(2 * from);
            List<byte[]> chain = ParentHashes(from, fdp, path.Nodes);
            byte[]? leafPh = path.LeafNode.Source == LeafNodeSource.Commit ? path.LeafNode.ParentHash : null;

            if (chain.Count == 0)
            {
                return leafPh is null;
            }

            return leafPh is not null && Bytes.Eq(leafPh, chain[0]);
        }

        private byte[] OriginalTreeHash(Dictionary<uint, (int count, byte[] hash)> cache, uint index,
            List<uint> parentExcept)
        {
            List<uint> except = parentExcept.Where(i => TreeMath.IsBelow(2 * i, index)).ToList();
            if (except.Count == 0)
            {
                return TreeHash(index);
            }

            if (cache.TryGetValue(index, out (int count, byte[] hash) entry) && entry.count == except.Count)
            {
                return entry.hash;
            }

            byte[] hash;
            if (TreeMath.IsLeaf(index))
            {
                hash = Suite.Hash(LeafHashInput(index / 2, null));
            }
            else
            {
                byte[] left = OriginalTreeHash(cache, TreeMath.Left(index), except);
                byte[] right = OriginalTreeHash(cache, TreeMath.Right(index), except);
                ParentNode? parent = NodeAt(index)?.Parent?.Clone();
                parent?.UnmergedLeaves.RemoveAll(except.Contains);
                hash = Suite.Hash(ParentHashInputForTree(parent, left, right));
            }

            cache[index] = (except.Count, hash);
            return hash;
        }

        private byte[] OriginalParentHash(Dictionary<uint, (int count, byte[] hash)> cache, uint parent,
            uint sibling)
        {
            ParentNode node = NodeAt(parent)!.Parent!;
            byte[] siblingHash = OriginalTreeHash(cache, sibling, node.UnmergedLeaves);
            return ParentHashOf(node.PublicKey, node.ParentHash, siblingHash);
        }

        private bool HasParentHash(uint child, byte[] target)
        {
            return Resolve(child).Any(n => NodeAt(n)!.ParentHashValue is { } ph && Bytes.Eq(ph, target));
        }

        /// <summary>Checks that every non-blank parent node is parent-hash-linked to one of its children.</summary>
        public bool ParentHashValid()
        {
            Dictionary<uint, (int, byte[])> cache = [];
            uint width = TreeMath.NodeWidth(Size);
            uint height = TreeMath.Level(TreeMath.Root(Size));
            for (uint level = 1; level <= height; level++)
            {
                uint stride = 2u << (int)level;
                uint start = (stride >> 1) - 1;
                for (uint p = start; p < width; p += stride)
                {
                    if (NodeAt(p) is null)
                    {
                        continue;
                    }

                    uint l = TreeMath.Left(p);
                    uint r = TreeMath.Right(p);
                    byte[] lh = OriginalParentHash(cache, p, r);
                    byte[] rh = OriginalParentHash(cache, p, l);
                    if (!HasParentHash(l, lh) && !HasParentHash(r, rh))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        public byte[] NodePublicKey(uint n)
        {
            return (NodeAt(n) ?? throw new MlsException("Blank node has no public key")).PublicKey;
        }

        public bool IsBlank(uint n)
        {
            return NodeAt(n) is null;
        }

        /// <summary>Generates a fresh path for <paramref name="from" /> and merges it into the tree.</summary>
        public TreeKemPrivateKey Update(uint from, byte[] leafSecret, byte[] groupId, SignaturePrivateKey sigPriv)
        {
            LeafNode current = GetLeaf(from) ?? throw new MlsException("Cannot update from blank node");

            TreeKemPrivateKey priv = TreeKemPrivateKey.Create(this, from, leafSecret);
            List<(uint node, List<uint> resolution)> dp = FilteredDirectPath(2 * from);
            List<UpdatePathNode> pathNodes = dp
                .Select(d => new UpdatePathNode { PublicKey = priv.PrivateKey(d.node)!.PublicKey })
                .ToList();

            List<byte[]> ph = ParentHashes(from, dp, pathNodes);
            byte[] ph0 = ph.Count > 0 ? ph[0] : [];

            LeafNode newLeaf = current.Clone();
            newLeaf.EncryptionKey = priv.PrivateKey(2 * from)!.PublicKey;
            newLeaf.Source = LeafNodeSource.Commit;
            newLeaf.ParentHash = ph0;
            newLeaf.Sign(sigPriv, groupId, from);

            Merge(from, new UpdatePath { LeafNode = newLeaf, Nodes = pathNodes });
            return priv;
        }

        /// <summary>Encrypts the path secrets of <paramref name="priv" /> to the copath resolutions.</summary>
        public UpdatePath Encap(TreeKemPrivateKey priv, byte[] context, List<uint> except)
        {
            List<UpdatePathNode> nodes = [];
            foreach ((uint n, List<uint> res) in FilteredDirectPath(2 * priv.Index))
            {
                List<uint> filtered = RemoveLeaves(res, except);
                byte[] pathSecret = priv.PathSecrets[n];
                List<HpkeCiphertext> cts = filtered
                    .Select(nr => Suite.EncryptWithLabel(NodePublicKey(nr), EncryptLabel.UpdatePathNode, context,
                        pathSecret))
                    .ToList();
                nodes.Add(new UpdatePathNode { PublicKey = priv.PeekPrivateKey(n)!.PublicKey, EncryptedPathSecret = cts });
            }

            return new UpdatePath { LeafNode = GetLeaf(priv.Index)!, Nodes = nodes };
        }

        public static List<uint> RemoveLeaves(List<uint> res, List<uint> exceptLeaves)
        {
            List<uint> copy = [..res];
            foreach (uint leaf in exceptLeaves)
            {
                copy.Remove(2 * leaf);
            }

            return copy;
        }

        public void Write(TlsWriter w)
        {
            if (Size == 0)
            {
                w.Vector(_ => { });
                return;
            }

            uint cut = Size - 1;
            while (cut > 0 && NodeAt(2 * cut) is null)
            {
                cut--;
            }

            w.Vector(_nodes.Take((int)(2 * cut + 1)), (x, n) => x.Optional(n, (y, node) => node.Write(y)));
        }

        public static TreeKemPublicKey Read(TlsReader r)
        {
            List<Node?> nodes = r.Vector(x => x.Optional(Node.Read));
            TreeKemPublicKey tree = new();
            if (nodes.Count == 0)
            {
                return tree;
            }

            if (nodes.Count % 2 == 0)
            {
                throw new MlsException("Malformed ratchet tree: even number of nodes");
            }

            if (nodes[^1] is null)
            {
                throw new MlsException("Ratchet tree does not use minimal encoding");
            }

            uint size = 1;
            while (TreeMath.NodeWidth(size) < nodes.Count)
            {
                size *= 2;
            }

            while (nodes.Count < TreeMath.NodeWidth(size))
            {
                nodes.Add(null);
            }

            for (int i = 0; i < nodes.Count; i++)
            {
                Node? node = nodes[i];
                if (node is null)
                {
                    continue;
                }

                bool atLeaf = i % 2 == 0;
                if (atLeaf && node.Leaf is null)
                {
                    throw new MlsException("Parent node in leaf node position");
                }

                if (!atLeaf && node.Parent is null)
                {
                    throw new MlsException("Leaf node in parent node position");
                }
            }

            tree.Size = size;
            tree._nodes = nodes;
            return tree;
        }
    }

    /// <summary>The private state of the ratchet tree for this member, ported from mlspp's TreeKEMPrivateKey.</summary>
    internal sealed class TreeKemPrivateKey
    {
        private TreeKemPrivateKey(uint index)
        {
            Index = index;
        }

        public uint Index { get; }
        public Dictionary<uint, byte[]> PathSecrets { get; private init; } = [];
        private Dictionary<uint, HpkePrivateKey> Cache { get; init; } = [];
        public byte[] UpdateSecret { get; private set; } = [];

        public TreeKemPrivateKey Clone()
        {
            return new TreeKemPrivateKey(Index)
            {
                PathSecrets = new Dictionary<uint, byte[]>(PathSecrets),
                Cache = new Dictionary<uint, HpkePrivateKey>(Cache),
                UpdateSecret = UpdateSecret
            };
        }

        public static TreeKemPrivateKey Solo(uint index, HpkePrivateKey leafPriv)
        {
            TreeKemPrivateKey priv = new(index);
            priv.Cache[2 * index] = leafPriv;
            return priv;
        }

        public static TreeKemPrivateKey Create(TreeKemPublicKey pub, uint from, byte[] leafSecret)
        {
            TreeKemPrivateKey priv = new(from);
            priv.Implant(pub, 2 * from, leafSecret);
            return priv;
        }

        public static TreeKemPrivateKey Joiner(TreeKemPublicKey pub, uint index, HpkePrivateKey leafPriv,
            uint intersect, byte[]? pathSecret)
        {
            TreeKemPrivateKey priv = new(index);
            priv.Cache[2 * index] = leafPriv;
            if (pathSecret is not null)
            {
                priv.Implant(pub, intersect, pathSecret);
            }

            return priv;
        }

        private void Implant(TreeKemPublicKey pub, uint start, byte[] pathSecret)
        {
            byte[] secret = pathSecret;
            PathSecrets[start] = secret;
            Cache.Remove(start);

            foreach ((uint n, List<uint> _) in pub.FilteredDirectPath(start))
            {
                secret = Suite.DeriveSecret(secret, "path");
                PathSecrets[n] = secret;
                Cache.Remove(n);
            }

            UpdateSecret = Suite.DeriveSecret(secret, "path");
        }

        /// <summary>Private key for a node without caching it.</summary>
        public HpkePrivateKey? PeekPrivateKey(uint n)
        {
            if (Cache.TryGetValue(n, out HpkePrivateKey? cached))
            {
                return cached;
            }

            return PathSecrets.TryGetValue(n, out byte[]? ps)
                ? HpkePrivateKey.Derive(Suite.DeriveSecret(ps, "node"))
                : null;
        }

        public HpkePrivateKey? PrivateKey(uint n)
        {
            HpkePrivateKey? priv = PeekPrivateKey(n);
            if (priv is not null)
            {
                Cache[n] = priv;
            }

            return priv;
        }

        private bool HavePrivateKey(uint n)
        {
            return PathSecrets.ContainsKey(n) || Cache.ContainsKey(n);
        }

        public byte[]? SharedPathSecret(uint toLeaf)
        {
            uint n = TreeMath.Ancestor(Index, toLeaf);
            return PathSecrets.GetValueOrDefault(n);
        }

        public void Decap(uint from, TreeKemPublicKey pub, byte[] context, UpdatePath path, List<uint> except)
        {
            uint ni = 2 * Index;
            List<(uint node, List<uint> resolution)> dp = pub.FilteredDirectPath(2 * from);
            if (dp.Count != path.Nodes.Count)
            {
                throw new MlsException("Malformed direct path");
            }

            int dpi = dp.FindIndex(d => TreeMath.IsBelow(ni, d.node));
            if (dpi < 0)
            {
                throw new MlsException("No overlap in path");
            }

            uint overlap = dp[dpi].node;
            List<uint> res = TreeKemPublicKey.RemoveLeaves(dp[dpi].resolution, except);
            if (res.Count != path.Nodes[dpi].EncryptedPathSecret.Count)
            {
                throw new MlsException("Malformed direct path node");
            }

            int resi = res.FindIndex(HavePrivateKey);
            if (resi < 0)
            {
                throw new MlsException("No private key to decrypt path secret");
            }

            HpkePrivateKey priv = PrivateKey(res[resi])!;
            byte[] pathSecret = Suite.DecryptWithLabel(priv, EncryptLabel.UpdatePathNode, context,
                path.Nodes[dpi].EncryptedPathSecret[resi]);
            Implant(pub, overlap, pathSecret);

            if (!Consistent(pub))
            {
                throw new MlsException("TreeKEMPublicKey inconsistent with TreeKEMPrivateKey");
            }
        }

        public void Truncate(uint size)
        {
            uint ni = 2 * (size - 1);
            foreach (uint n in PathSecrets.Keys.Where(k => k > ni).ToList())
            {
                PathSecrets.Remove(n);
                Cache.Remove(n);
            }
        }

        public bool Consistent(TreeKemPublicKey pub)
        {
            foreach (uint n in PathSecrets.Keys.ToList())
            {
                PrivateKey(n);
            }

            return Cache.All(entry => pub.IsBlank(entry.Key) ||
                                      Bytes.Eq(entry.Value.PublicKey, pub.NodePublicKey(entry.Key)));
        }
    }
}
