using System.Collections.Generic;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Builders
{
    public class ModalBuilder
    {
        private readonly List<MessageComponent> components = new();
        private string Title = "";
        public string CustomId { get; private set; }

        public ModalSubmit Build()
        {
            List<MessageComponent> modalComponents = new();

            foreach (MessageComponent component in components)
            {
                if (component is Label)
                {
                    modalComponents.Add(component);
                }
                else
                {
                    ActionRow actionRow = new();
                    actionRow.components.Add(component);
                    modalComponents.Add(actionRow);
                }
            }

            return new ModalSubmit(Title, CustomId, modalComponents);
        }

        public ModalBuilder WithTitle(string title)
        {
            Title = title;
            return this;
        }

        public ModalBuilder WithCustomId(string CustomId)
        {
            this.CustomId = CustomId;
            return this;
        }

        public ModalBuilder AddTextInput(string label, string customId,
            TextInputStyles inputStyle = TextInputStyles.Short, string? placeholder = null, bool required = true)
        {
            components.Add(new TextInput(customId, inputStyle, label, placeholder: placeholder, required: required));
            return this;
        }

        /// <summary>Adds any modal input inside a Label, the only way to add radio groups, checkboxes and file uploads</summary>
        public ModalBuilder AddLabel(string label, MessageComponent component, string? description = null)
        {
            components.Add(new Label(label, component, description));
            return this;
        }

        public ModalBuilder AddRadioGroup(string label, string customId, List<ChoiceOption> options,
            bool required = true, string? description = null)
        {
            return AddLabel(label, new RadioGroup(customId, options, required), description);
        }

        public ModalBuilder AddCheckboxGroup(string label, string customId, List<ChoiceOption> options,
            int? minValues = null, int? maxValues = null, bool required = true, string? description = null)
        {
            return AddLabel(label, new CheckboxGroup(customId, options, minValues, maxValues, required), description);
        }

        public ModalBuilder AddCheckbox(string label, string customId, bool? defaultValue = null,
            string? description = null)
        {
            return AddLabel(label, new Checkbox(customId, defaultValue), description);
        }

        /// <param name="fileTypes">image, video, audio or file extensions such as .png; null allows any file</param>
        public ModalBuilder AddFileUpload(string label, string customId, int? minValues = null, int? maxValues = null,
            bool required = true, List<string>? fileTypes = null, string? description = null)
        {
            return AddLabel(label, new FileUpload(customId, minValues, maxValues, required, fileTypes), description);
        }
    }
}