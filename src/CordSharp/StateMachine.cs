using System;
using CordSharp.Logging;

namespace CordSharp
{
    public class StateMachine<Type>
    {
        private readonly IDiscordLogger logger;

        private readonly string prefix;

        public StateMachine(IDiscordLogger logger, string prefix = "")
        {
            oldState = default;
            state = default;
            this.logger = logger;
            this.prefix = prefix;
        }

        public Type oldState { get; private set; }

        /// <summary>Raised after every change with the old and the new state, on the thread that changed it</summary>
        public event Action<Type, Type> Changed;
        public Type state { get; private set; }

        public void SetState(Type newState)
        {
            if (!newState.Equals(state))
            {
                oldState = state;
                state = newState;
                _ = logger.WriteLog($"{prefix}Client state changed {state.ToString()} from {oldState.ToString()}");
                try
                {
                    Changed?.Invoke(oldState, newState);
                }
                catch (Exception e)
                {
                    _ = logger.WriteLog($"{prefix}State change handler failed: {e}", LogLevel.Error);
                }
            }
        }
    }
}