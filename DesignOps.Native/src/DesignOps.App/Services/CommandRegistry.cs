using System;
using System.Collections.Generic;
using System.Linq;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Services;

public class CommandRegistry : ICommandRegistry
{
    private readonly List<IAppCommand> _commands = new();

    public void RegisterCommand(IAppCommand command)
    {
        if (command == null) throw new ArgumentNullException(nameof(command));
        if (!_commands.Any(c => c.Id == command.Id))
        {
            _commands.Add(command);
        }
    }

    public IEnumerable<IAppCommand> GetAllCommands()
    {
        return _commands.AsReadOnly();
    }

    public IEnumerable<IAppCommand> SearchCommands(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return GetAllCommands();
        }

        var normalizedQuery = query.Trim().ToLowerInvariant();
        return _commands.Where(c =>
            c.Name.ToLowerInvariant().Contains(normalizedQuery) ||
            c.Description.ToLowerInvariant().Contains(normalizedQuery))
            .OrderBy(c => c.Name.ToLowerInvariant().StartsWith(normalizedQuery) ? 0 : 1)
            .ToList();
    }
}
