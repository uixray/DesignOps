using DesignOps.Core.Typography;

namespace DesignOps.Core.Contracts;

public interface ITypographyService
{
    TypographyResult Transform(string text, TypographyOptions? options = null);
}
