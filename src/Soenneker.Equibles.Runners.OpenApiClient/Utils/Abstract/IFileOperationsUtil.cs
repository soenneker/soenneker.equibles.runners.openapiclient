using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Equibles.Runners.OpenApiClient.Utils.Abstract;

/// <summary>Generates the Equibles client from the API description.</summary>
public interface IFileOperationsUtil
{
    /// <summary>Writes a local preview when Equibles:OutputDirectory is set, otherwise builds and pushes the client.</summary>
    ValueTask Process(CancellationToken cancellationToken = default);
}
