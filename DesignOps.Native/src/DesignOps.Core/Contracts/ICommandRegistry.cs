using System.Collections.Generic;

namespace DesignOps.Core.Contracts;

public interface ICommandRegistry
{
    void RegisterCommand(IAppCommand command);
    IEnumerable<IAppCommand> GetAllCommands();
    IEnumerable<IAppCommand> SearchCommands(string query);
}
