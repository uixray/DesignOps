using System.Collections.Generic;
using System.Threading.Tasks;

namespace DesignOps.Core.Contracts;

public interface IAppCommand
{
    string Id { get; }
    string Name { get; }
    string Description { get; }
    string Icon { get; }
    Task ExecuteAsync();
}
