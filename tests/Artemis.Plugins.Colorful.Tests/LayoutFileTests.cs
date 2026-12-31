namespace Artemis.Plugins.Colorful.Tests;

public class LayoutFileTests
{
    [Fact]
    public void EnsureContent_ManyCallersAtOnce_AllSucceed()
    {
        string directory = Directory.CreateTempSubdirectory("layout-file-test-").FullName;
        try
        {
            string content = new('x', 50_000);
            for (int round = 0; round < 20; round++)
            {
                string path = Path.Combine(directory, $"{round}.xml");
                Parallel.For(0, 16, _ => LayoutFile.EnsureContent(path, content));
                Assert.Equal(content, File.ReadAllText(path));
            }
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }
}
