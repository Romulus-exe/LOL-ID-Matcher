using LOL_ID_Matcher.Shared.Models;

namespace LOL_ID_Matcher.Shared.Services;

public interface IPlayerStore
{
    Task<List<PlayerLink>> GetAllAsync();
    Task AddAsync(PlayerLink player);
    Task UpdateAsync(PlayerLink player);
    Task UpdateManyAsync(IEnumerable<PlayerLink> players);
    Task DeleteAsync(Guid id);
}
