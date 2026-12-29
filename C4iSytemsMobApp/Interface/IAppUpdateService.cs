
namespace C4iSytemsMobApp.Interface
{
    public interface IAppUpdateService
    {
        Task<bool> CheckForUpdateAsync();
        Task<bool> CheckForUpdateInBackgroundAsync();

        /// <summary>"Check for Updates..." button: checks and always shows the guard a result.</summary>
        Task CheckForUpdateFromMenuAsync();
    }
}
