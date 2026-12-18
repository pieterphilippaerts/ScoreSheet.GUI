using System;

namespace PieterP.Shared.Services {
    public interface IClock {
        /// <summary>Current local date and time for application logic.</summary>
        DateTime Now { get; }
    }
}
