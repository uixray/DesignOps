using System.Threading.Tasks;

namespace DesignOps.Core.Contracts;

public interface IBackendClient
{
    Task<string> TypographAsync(string text);
    Task<string> TranslateAsync(string text);
}
