using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace CordSharp.DiscordTypes.RestTypes
{
    public enum InteractionType
    {
        PING = 1,
        APPLICATION_COMMAND = 2,
        MESSAGE_COMPONENT = 3,
        APPLICATION_COMMAND_AUTOCOMPLETE = 4,
        MODAL_SUBMIT = 5
    }

    public class Interaction : DiscordObject
    {
        /// <summary>The bot's permissions in the channel, as a decimal string</summary>
        public string app_permissions;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong application_id;

        /// <summary>Max upload size in bytes for responses to this interaction</summary>
        public long? attachment_size_limit;

        /// <summary>Installation context (0 guild, 1 user) -> the id of the installing guild or user</summary>
        public Dictionary<string, string> authorizing_integration_owners;

        public Channel channel;

        /// <summary>Where the interaction was triggered: guild, bot DM or a private channel</summary>
        public InteractionContextTypes? context;

        public InteractionData data;

        /// <summary>The user's entitlements for the app (premium subscriptions)</summary>
        public List<Newtonsoft.Json.Linq.JObject> entitlements;

        [JsonIgnore] public CommandError error = CommandError.NoError;

        public Guild guild;

        /// <summary>The guild's preferred locale</summary>
        public string guild_locale;

        [JsonConverter(typeof(SnowflakeConverterNull))]
        public ulong guild_id;

        [JsonConverter(typeof(SnowflakeConverter))]
        public ulong id = 0;

        /// <summary>The invoking user's language, not sent for PING</summary>
        public string locale;

        public GuildMember member;
        public Message message;
        public string token = null;
        public InteractionType type;
        public User user;
        public int version;
        /// <summary>The gateway client the interaction came from. Setting it also sets <see cref="Rest" />.</summary>
        [JsonIgnore]
        public DiscordClient client
        {
            set => Rest = value?.discordRest;
        }

        /// <summary>
        ///     Where the responses go: the client's REST, or the one of a REST-only <see cref="DiscordHttpReceiver" />.
        ///     The client sets it for interactions it delivers.
        /// </summary>
        [JsonIgnore]
        public DiscordRest Rest { get; set; }

        private DiscordRest rest => Rest ??
                                    throw new InvalidOperationException(
                                        "The interaction has no REST client to respond with, set Rest first");

        public User User => user != null ? user : member.user;

        /// <summary>The application id for webhook routes. Falls back to the bot id for old payloads.</summary>
        [JsonIgnore]
        public ulong ApplicationId => application_id != 0 ? application_id : rest.ApplicationId;

        private string WebhookRoute => $"/webhooks/{ApplicationId}/{token}";

        /// <summary>
        ///     Set while the HTTP request this interaction came with waits for its answer (see
        ///     <see cref="DiscordHttpReceiver" />): the first response without files completes it and goes back as
        ///     that answer instead of a callback request. Null for gateway interactions.
        /// </summary>
        private TaskCompletionSource<InteractionResponse> httpResponse;

        /// <summary>The first response, or null when the request is to be answered with 202 (callback instead)</summary>
        internal Task<InteractionResponse> ExpectHttpResponse()
        {
            httpResponse = new TaskCompletionSource<InteractionResponse>(TaskCreationOptions
                .RunContinuationsAsynchronously);
            return httpResponse.Task;
        }

        /// <summary>The request is answered with 202 now, every response from here on uses the callback endpoint</summary>
        internal void ReleaseHttpResponse()
        {
            httpResponse?.TrySetResult(null);
        }

        private static List<Embed> ToList(Embed embed)
        {
            return embed != null ? new List<Embed> { embed } : null;
        }

        /// <summary>Attachment metadata for the files, so Discord can match them up (files[n] -> id n)</summary>
        private static List<Attachment> AttachmentsFor(List<Attachment> files)
        {
            return files != null && files.Count > 0 ? files : null;
        }

        private static List<FormPart> FormParts(List<Attachment> files)
        {
            List<FormPart> parts = new();
            if (files != null)
            {
                foreach (Attachment attachment in files)
                {
                    if (attachment?.fileData != null)
                    {
                        parts.Add(attachment.fileData);
                    }
                }
            }

            return parts;
        }

        /// <summary>Sends any interaction response</summary>
        public async ValueTask<bool> RespondAsync(InteractionResponse body, List<Attachment>? files = null)
        {
            if (string.IsNullOrEmpty(token) || id == 0)
            {
                return false;
            }

            ApplyDefaultMentions(body.data);
            List<FormPart> parts = FormParts(files);
            if (parts.Count == 0 && httpResponse != null && httpResponse.TrySetResult(body))
            {
                // Goes back as the answer to Discord's request. Discord doesn't say whether it took it.
                return true;
            }

            // Files need multipart, which only the callback takes: the request gets its 202 first
            ReleaseHttpResponse();
            HttpResponseMessage response = await rest.RequestAsync(HttpMethod.Post,
                $"/interactions/{id}/{token}/callback", body, parts);
            return response.IsSuccessStatusCode;
        }

        /// <summary>
        ///     Sends the response with <c>?with_response=true</c>, so Discord returns the created message (or activity
        ///     instance). Null when the request failed.
        /// </summary>
        public async Task<InteractionCallbackResponse> InteractionResponseWithResultAsync(InteractionResponse body,
            List<Attachment>? files = null)
        {
            if (string.IsNullOrEmpty(token) || id == 0)
            {
                return null;
            }

            ApplyDefaultMentions(body.data);
            // The result only comes from the callback endpoint
            ReleaseHttpResponse();
            string url = $"/interactions/{id}/{token}/callback?with_response=true";
            return (await rest.RequestAsync<InteractionCallbackResponse>(HttpMethod.Post, url, body,
                FormParts(files))).Value;
        }

        private void ApplyDefaultMentions(InteractionCallbackData data)
        {
            // Only message responses take allowed_mentions, not modals or autocomplete results
            if (data != null && data.allowed_mentions == null && data is not ModalSubmit && data.choices == null)
            {
                data.allowed_mentions = rest.DefaultAllowedMentions;
            }
        }

        /// <param name="files">Attachments created with file data (the Attachment constructors that take a file)</param>
        public async ValueTask<bool> RespondAsync(string? content = null, bool ephemeral = false, Embed? embed = null,
            List<MessageComponent>? components = null, List<Attachment>? files = null,
            AllowedMentions? allowedMentions = null, Poll? poll = null, MessageFlags flags = MessageFlags.None)
        {
            if (ephemeral)
            {
                flags |= MessageFlags.EPHEMERAL;
            }

            InteractionResponse interactionResponse = new(InteractionCallbackType.CHANNEL_MESSAGE_WITH_SOURCE,
                new InteractionCallbackData(content: content, flags: flags == MessageFlags.None ? null : (int)flags,
                    components: components, embeds: ToList(embed), attachments: AttachmentsFor(files),
                    allowed_mentions: allowedMentions, poll: poll));

            return await RespondAsync(interactionResponse, files);
        }

        public async ValueTask<bool> DeferAsync(bool ephemeral = true)
        {
            InteractionResponse body = new(InteractionCallbackType.DEFERRED_CHANNEL_MESSAGE_WITH_SOURCE,
                new InteractionCallbackData(flags: ephemeral ? (int)MessageFlags.EPHEMERAL : null));

            return await RespondAsync(body);
        }

        /// <summary>For component clicks: edits the message the component is on (UPDATE_MESSAGE)</summary>
        public async ValueTask<bool> UpdateMessageAsync(string? content = null, Embed? embed = null,
            List<MessageComponent>? components = null, List<Attachment>? files = null, List<Embed>? embeds = null)
        {
            InteractionResponse body = new(InteractionCallbackType.UPDATE_MESSAGE,
                new InteractionCallbackData(content: content, components: components, embeds: embeds ?? ToList(embed),
                    attachments: AttachmentsFor(files)));

            return await RespondAsync(body, files);
        }

        /// <summary>
        ///     For component clicks: acknowledges without changing anything yet (DEFERRED_UPDATE_MESSAGE). Edit the
        ///     message later with <see cref="EditOriginalInteractionResponse" />.
        /// </summary>
        public async ValueTask<bool> DeferUpdateAsync()
        {
            return await RespondAsync(new InteractionResponse(InteractionCallbackType.DEFERRED_UPDATE_MESSAGE, null));
        }

        /// <summary>
        ///     Opens the bot's Discord Activity for the user (LAUNCH_ACTIVITY). False when Discord refused it, e.g.
        ///     Activities are not enabled for the application.
        /// </summary>
        public async ValueTask<bool> LaunchActivityAsync()
        {
            return await RespondAsync(new InteractionResponse(InteractionCallbackType.LAUNCH_ACTIVITY, null));
        }

        /// <summary>Answers an autocomplete interaction with up to 25 choices</summary>
        public async ValueTask<bool> AutocompleteAsync(List<CommandOptionChoice> choices)
        {
            InteractionCallbackData data = new() { choices = choices ?? new List<CommandOptionChoice>() };
            if (data.choices.Count > 25)
            {
                data.choices = data.choices.GetRange(0, 25);
            }

            return await RespondAsync(new InteractionResponse(
                InteractionCallbackType.APPLICATION_COMMAND_AUTOCOMPLETE_RESULT, data));
        }

        public async ValueTask<bool> RespondWithModalAsync(ModalSubmit modalSubmit)
        {
            InteractionResponse body = new(InteractionCallbackType.MODAL, modalSubmit);

            return await RespondAsync(body);
        }

        public async ValueTask<bool> EditOriginalInteractionResponse(string? content = null, bool ephemeral = false,
            Embed? embed = null, List<MessageComponent>? components = null, List<Attachment>? files = null,
            List<Embed>? embeds = null)
        {
            Message body = new(content: content, components: components, embeds: embeds ?? ToList(embed),
                attachments: AttachmentsFor(files));
            body.allowed_mentions = rest.DefaultAllowedMentions;

            HttpResponseMessage response = await rest.RequestAsync(HttpMethod.Patch,
                $"{WebhookRoute}/messages/@original", body, FormParts(files));
            return response.IsSuccessStatusCode;
        }

        /// <summary>The message the first response created, null when it failed</summary>
        public async Task<Message> GetOriginalResponseAsync()
        {
            return (await rest.RequestAsync<Message>(HttpMethod.Get, $"{WebhookRoute}/messages/@original"))
                .Value;
        }

        public async Task DeleteOriginalResponseAsync()
        {
            await rest.RequestAsync(HttpMethod.Delete, $"{WebhookRoute}/messages/@original");
        }

        /// <summary>
        ///     Sends another message after the first response (works for 15 minutes). Unlike editing the original,
        ///     a follow-up can be public after an ephemeral deferral and the other way round.
        /// </summary>
        /// <returns>The sent message, null when it failed</returns>
        public async Task<Message> FollowupAsync(string? content = null, bool ephemeral = false, Embed? embed = null,
            List<MessageComponent>? components = null, List<Attachment>? files = null, List<Embed>? embeds = null,
            AllowedMentions? allowedMentions = null, Poll? poll = null, MessageFlags flags = MessageFlags.None)
        {
            if (ephemeral)
            {
                flags |= MessageFlags.EPHEMERAL;
            }

            Message body = new(content: content, components: components, embeds: embeds ?? ToList(embed),
                attachments: AttachmentsFor(files))
            {
                flags = flags == MessageFlags.None ? null : (int)flags,
                allowed_mentions = allowedMentions ?? rest.DefaultAllowedMentions,
                poll = poll
            };

            DiscordResponse<Message> response =
                await rest.RequestAsync<Message>(HttpMethod.Post, WebhookRoute, body, FormParts(files));
            return response.Value;
        }

        public async Task<bool> EditFollowupAsync(ulong messageId, string? content = null, Embed? embed = null,
            List<MessageComponent>? components = null, List<Attachment>? files = null, List<Embed>? embeds = null)
        {
            Message body = new(content: content, components: components, embeds: embeds ?? ToList(embed),
                attachments: AttachmentsFor(files));
            body.allowed_mentions = rest.DefaultAllowedMentions;

            HttpResponseMessage response = await rest.RequestAsync(HttpMethod.Patch,
                $"{WebhookRoute}/messages/{messageId}", body, FormParts(files));
            return response.IsSuccessStatusCode;
        }

        public async Task<bool> DeleteFollowupAsync(ulong messageId)
        {
            HttpResponseMessage response =
                await rest.RequestAsync(HttpMethod.Delete, $"{WebhookRoute}/messages/{messageId}");
            return response.IsSuccessStatusCode;
        }

        /// <summary>The bot's permissions in the channel the interaction came from</summary>
        [JsonIgnore]
        public Permissions AppPermissions => PremissiondUtil.Parse(app_permissions);
    }
}
