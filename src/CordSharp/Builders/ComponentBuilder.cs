using System.Collections.Generic;
using CordSharp.DiscordTypes.RestTypes;

namespace CordSharp.Builders
{
    public class ComponentBuilder
    {
        private readonly List<Button> buttons = new();
        private readonly List<MessageComponent> list = new();
        private readonly List<SelectMenu> menus = new();

        public ComponentBuilder AddRow(ActionRowBuilder rowBuilder)
        {
            list.Add(rowBuilder.Build());
            return this;
        }

        public List<MessageComponent> Build()
        {
            if (buttons.Count > 0)
            {
                ActionRow actionRow = new();
                foreach (Button? button in buttons)
                {
                    if (actionRow.components.Count == 5)
                    {
                        list.Add(actionRow);
                        actionRow = new ActionRow();
                    }

                    actionRow.components.Add(button);
                }

                list.Add(actionRow);
            }

            if (menus.Count > 0)
            {
                foreach (SelectMenu? menu in menus)
                {
                    ActionRow actionRow = new();
                    actionRow.components.Add(menu);
                    list.Add(actionRow);
                }
            }

            return list;
        }

        public ComponentBuilder WithButton(string label, string value)
        {
            Button button = new(value, 1, label);
            buttons.Add(button);

            return this;
        }

        public ComponentBuilder WithSelectMenu(string custom_id, List<SelectMenuOptionBuilder> menu,
            ComponentTypes type = ComponentTypes.StringSelect)
        {
            if (type == ComponentTypes.StringSelect)
            {
                List<SelectOption> options = new();
                foreach (SelectMenuOptionBuilder? op in menu)
                {
                    options.Add(op.Build());
                }

                SelectMenu selectMenu = new(custom_id, type, options);
                menus.Add(selectMenu);
            }

            return this;
        }
    }
}