namespace ConfIT.Variable.Exception;

public class VariableCollisionException : InvalidOperationException
{
    public VariableCollisionException(string testName, string varName)
        : base($"Variable '{varName}' already extracted by test '{testName}'. " +
               $"Each variable name can only be extracted once per test, and test names are shared by the whole " +
               $"run: a second test class running a test of the same name collides too. Use a distinct name.")
    {
    }
}