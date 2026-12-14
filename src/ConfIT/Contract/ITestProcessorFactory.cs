namespace ConfIT.Contract;

public interface ITestProcessorFactory
{
    /// <returns>The processor for this test, or null when the test needs none.</returns>
    ITestProcessor? GetTestProcessor(string testName);
}