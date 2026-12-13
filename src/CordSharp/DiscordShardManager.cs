using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using CordSharp.DiscordTypes.Gateway;
using CordSharp.DiscordTypes.RestTypes;
using CordSharp.Gateway;
using CordSharp.Logging;
using CordSharp.SlashCommands;

namespace CordSharp
{
    /// <summary>
    ///     Runs a bot as several shards, one <see cref="DiscordClient" /> each. Discord requires sharding from 2500
    ///     guilds.
    ///     <para>
    ///         All shards share one <see cref="DiscordRest" /> (REST rate limits are per bot) and one identify gate,
    ///         which spends the identify quota and keeps to <see cref="SessionStartLimit.max_concurrency" />: shards
    ///         with the same <c>shard_id % max_concurrency</c> identify at least 5 s apart, the others in parallel.
    ///     </para>
    ///     <para>
    ///         Each shard only sees the guilds Discord assigned to it (<see cref="GetShard" />). DMs arrive on shard 0
    ///         only. Voice must be started from the guild's own shard.
    ///     </para>
    /// </summary>
    public sealed class DiscordShardManager
    {
        private readonly List<DiscordClient> shards;
        private readonly IdentifyGate identifyGate;

        private DiscordShardManager(List<DiscordClient> shards, IdentifyGate identifyGate)
        {
            this.shards = shards;
            this.identifyGate = identifyGate;
        }

        /// <summary>One client per shard, index = shard id</summary>
        public IReadOnlyList<DiscordClient> Shards => shards;

        public int ShardCount => shards.Count;

        /// <summary>The REST client all shards share</summary>
        public DiscordRest Rest => shards[0].discordRest;

        /// <summary>The slash command registry all shards share</summary>
        public SlashCommandManager Commands => shards[0].Commands;

        public User CurrentUser => shards[0].CurrentUser;

        /// <summary>Identify quota shared by all shards, counted down locally</summary>
        public SessionStartLimit SessionStartLimit => identifyGate.Limit;

        /// <summary>Every cached guild, across all shards</summary>
        public IEnumerable<GuildCreate> Guilds => shards.SelectMany(s => s.guilds);

        /// <summary>
        ///     Logs in once and sets up the shards without connecting. Configure them (e.g.
        ///     <see cref="DiscordClient.Intents" />, <see cref="DiscordClient.UseCompression" />) and add handlers, then call
        ///     <see cref="Start" />.
        /// </summary>
        /// <param name="shardCount">Number of shards; null uses the count Discord recommends</param>
        public static Task<DiscordShardManager> CreateAsync(string token, IDiscordLogger logger, int? shardCount = null,
            uint messagesToCache = 400)
        {
            return CreateAsync(token, logger, shardCount, messagesToCache, null);
        }

        internal static async Task<DiscordShardManager> CreateAsync(string token, IDiscordLogger? logger,
            int? shardCount, uint messagesToCache, HttpMessageHandler? httpHandler)
        {
            if (shardCount is <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(shardCount), "Need at least one shard");
            }

            logger ??= NullDiscordLogger.Instance;

            // Shard 0 owns the shared REST client; the others are built around it
            DiscordClient first = new(token, logger, messagesToCache, httpHandler);
            DiscordRest rest = first.discordRest;

            DiscordResponse<User> me = await rest.GetMeAsync();
            if (!me.IsSuccess || me.Value == null)
            {
                throw new Exception("Unable to get user");
            }

            GatewayInfo info = await DiscordClient.GetGatewayInfoAsync(rest);
            IdentifyGate gate = DiscordClient.CreateIdentifyGate(rest, logger);
            gate.SetLimit(info.session_start_limit);

            int count = shardCount ?? Math.Max(info.shards, 1);
            List<DiscordClient> shards = new(count) { first };
            for (int i = 1; i < count; i++)
            {
                shards.Add(new DiscordClient(token, logger, messagesToCache, null, rest, first.Commands));
            }

            for (int i = 0; i < count; i++)
            {
                shards[i].ShardId = i;
                shards[i].ShardCount = count;
                shards[i].UseLogin(me.Value, info, gate);
            }

            _ = logger.WriteLog($"Sharding: {count} shards (Discord recommends {info.shards}), " +
                                $"max concurrency {info.session_start_limit?.max_concurrency ?? 1}");
            return new DiscordShardManager(shards, gate);
        }

        /// <summary>The shard id Discord assigns a guild to: <c>(guild_id &gt;&gt; 22) % shard_count</c></summary>
        public static int ShardIdFor(ulong guildId, int shardCount)
        {
            return (int)((guildId >> 22) % (ulong)shardCount);
        }

        /// <summary>The shard that receives the events of <paramref name="guildId" /></summary>
        public DiscordClient GetShard(ulong guildId)
        {
            return shards[ShardIdFor(guildId, shards.Count)];
        }

        public GuildCreate GetCachedGuild(ulong guildId)
        {
            return GetShard(guildId).GetCachedGuild(guildId);
        }

        /// <summary>Adds the same handler to every shard</summary>
        public void AddClientHandler(ClientHandler handler)
        {
            foreach (DiscordClient shard in shards)
            {
                shard.AddClientHandler(handler);
            }
        }

        /// <summary>Adds a handler per shard, for handlers that need to know their client</summary>
        public void AddClientHandler(Func<DiscordClient, ClientHandler> createHandler)
        {
            foreach (DiscordClient shard in shards)
            {
                shard.AddClientHandler(createHandler(shard));
            }
        }

        /// <summary>
        ///     Starts every shard. They connect at once; the identify gate makes them wait for their turn, so the
        ///     last shard of a large bot can take a while to become ready.
        /// </summary>
        public void Start()
        {
            foreach (DiscordClient shard in shards)
            {
                shard.Start();
            }
        }

        public void Stop()
        {
            foreach (DiscordClient shard in shards)
            {
                shard.Stop();
            }
        }

        /// <summary>Starts every shard and waits until all are READY. Cancelling stops them.</summary>
        public Task StartAsync(CancellationToken ct = default)
        {
            return Task.WhenAll(shards.Select(shard => shard.StartAsync(ct)));
        }

        /// <summary>Stops every shard and waits for their gateway threads</summary>
        public Task StopAsync()
        {
            return Task.WhenAll(shards.Select(shard => shard.StopAsync()));
        }

        /// <summary>Sets the presence on every shard</summary>
        public bool SetPresence(StatusTypes status, Activity? activity = null)
        {
            bool all = true;
            foreach (DiscordClient shard in shards)
            {
                all &= shard.SetPresence(status, activity);
            }

            return all;
        }
    }
}
