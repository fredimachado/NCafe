using Microsoft.Extensions.Configuration;

namespace NCafe.Contracts;

internal static class RepositoryFiles
{
    public static DirectoryInfo Root()
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "NCafe.slnx")))
            {
                return directory;
            }
        }

        throw new DirectoryNotFoundException($"Could not find NCafe.slnx above {AppContext.BaseDirectory}.");
    }

    public static IConfiguration WorkerSettings(string context)
        => new ConfigurationBuilder()
            .SetBasePath(Root().FullName)
            .AddJsonFile($"src/{context}/NCafe.{context}.Worker/appsettings.json")
            .Build();
}
