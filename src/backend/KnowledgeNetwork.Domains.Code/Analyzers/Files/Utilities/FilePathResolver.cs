using KnowledgeNetwork.Domains.Code.Analyzers.Files.Abstractions;
using KnowledgeNetwork.Domains.Code.Models.Files;

namespace KnowledgeNetwork.Domains.Code.Analyzers.Files.Utilities;

public class FilePathResolver : IFilePathResolver
{
    public string GetRelativePath(string filePath)
    {
        var currentDirectory = Directory.GetCurrentDirectory();
        var uri = new Uri(currentDirectory + Path.DirectorySeparatorChar);
        var fileUri = new Uri(filePath);
        
        return uri.IsBaseOf(fileUri) 
            ? Uri.UnescapeDataString(uri.MakeRelativeUri(fileUri).ToString().Replace('/', Path.DirectorySeparatorChar)) 
            : filePath;
    }

    public FileType DetermineFileType(string fileName, string filePath)
    {
        var lowerFileName = fileName.ToLowerInvariant();
        var lowerPath = filePath.ToLowerInvariant();

        if (lowerFileName.Contains("test") || lowerPath.Contains("test"))
            return FileType.Test;
        
        if (lowerFileName.EndsWith(".designer.cs"))
            return FileType.Designer;
        
        if (lowerFileName.EndsWith(".g.cs") || lowerFileName.EndsWith(".generated.cs"))
            return FileType.Generated;
        
        if (lowerFileName.Contains("config") || lowerFileName.EndsWith(".config"))
            return FileType.Configuration;
        
        if (lowerFileName.Contains("resource") || lowerFileName.EndsWith(".resx"))
            return FileType.Resource;

        return FileType.Source;
    }
}