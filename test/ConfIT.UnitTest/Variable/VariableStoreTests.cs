namespace ConfIT.UnitTest.Variable;

public class VariableStoreTests
{
    [Fact]
    public void Set_AndResolveShortName_ReturnsValue()
    {
        // Given
        var store = new VariableStore();
        store.Set("ShouldCreateUser", "userId", new JValue("abc-123"));

        // When
        var result = store.Resolve("userId");

        // Then
        result.Value<string>().Should().Be("abc-123");
    }

    [Fact]
    public void Set_AndResolveFullPrefix_ReturnsValue()
    {
        // Given
        var store = new VariableStore();
        store.Set("ShouldCreateUser", "userId", new JValue("abc-123"));

        // When
        var result = store.Resolve("ShouldCreateUser", "userId");

        // Then
        result.Value<string>().Should().Be("abc-123");
    }

    [Fact]
    public void Set_SameTestNameAndVarNameTwice_ThrowsCollisionException()
    {
        // Given
        var store = new VariableStore();
        store.Set("ShouldCreateUser", "userId", new JValue("abc-123"));

        // When
        var act = () => store.Set("ShouldCreateUser", "userId", new JValue("xyz-456"));

        // Then
        act.Should().Throw<VariableCollisionException>()
            .WithMessage("*userId*ShouldCreateUser*");
    }

    [Fact]
    public void Set_SameVarNameDifferentTests_ThrowsAmbiguousOnShortResolve()
    {
        // Given
        var store = new VariableStore();
        store.Set("ShouldCreateUser", "userId", new JValue("abc-123"));
        store.Set("ShouldCreateAnotherUser", "userId", new JValue("xyz-456"));

        // When
        var act = () => store.Resolve("userId");

        // Then
        act.Should().Throw<AmbiguousVariableException>()
            .WithMessage("*userId*ShouldCreateUser*ShouldCreateAnotherUser*");
    }

    [Fact]
    public void Set_SameVarNameDifferentTests_FullPrefixResolvesEachIndependently()
    {
        // Given
        var store = new VariableStore();
        store.Set("ShouldCreateUser", "userId", new JValue("abc-123"));
        store.Set("ShouldCreateAnotherUser", "userId", new JValue("xyz-456"));

        // When / Then
        store.Resolve("ShouldCreateUser", "userId").Value<string>().Should().Be("abc-123");
        store.Resolve("ShouldCreateAnotherUser", "userId").Value<string>().Should().Be("xyz-456");
    }

    [Fact]
    public void Resolve_UndefinedShortName_ThrowsUndefinedException()
    {
        // Given
        var store = new VariableStore();

        // When
        var act = () => store.Resolve("userId");

        // Then
        act.Should().Throw<UndefinedVariableException>().WithMessage("*userId*");
    }

    [Fact]
    public void Resolve_UndefinedFullPrefix_ThrowsUndefinedException()
    {
        // Given
        var store = new VariableStore();

        // When
        var act = () => store.Resolve("ShouldCreateUser", "userId");

        // Then
        act.Should().Throw<UndefinedVariableException>().WithMessage("*ShouldCreateUser*userId*");
    }

    [Fact]
    public void Set_MultipleVarsSameTest_AllResolveIndependently()
    {
        // Given
        var store = new VariableStore();
        store.Set("ShouldCreateUser", "userId", new JValue("abc-123"));
        store.Set("ShouldCreateUser", "userEmail", new JValue("alice@example.com"));

        // When / Then
        store.Resolve("userId").Value<string>().Should().Be("abc-123");
        store.Resolve("userEmail").Value<string>().Should().Be("alice@example.com");
    }

    [Fact]
    public void Set_PreservesJTokenType_Number()
    {
        // Given
        var store = new VariableStore();
        store.Set("ShouldCreateUser", "score", new JValue(42));

        // When
        var result = store.Resolve("score");

        // Then
        result.Type.Should().Be(JTokenType.Integer);
        result.Value<int>().Should().Be(42);
    }

    #region Test vars

    [Fact]
    public void SetLocal_AndResolveFullPrefix_ReturnsValue()
    {
        // Given
        var store = new VariableStore();
        store.SetLocal("CreateUser", "email", new JValue("a@example.com"));

        // When
        var result = store.Resolve("CreateUser", "email");

        // Then
        result.Value<string>().Should().Be("a@example.com");
    }

    [Fact]
    public void SetLocal_ResolveShortName_IsNotReachable()
    {
        // Given
        var store = new VariableStore();
        store.SetLocal("CreateUser", "email", new JValue("a@example.com"));

        // When
        Action act = () => store.Resolve("email");

        // Then
        act.Should().Throw<UndefinedVariableException>();
    }

    [Fact]
    public void SetLocal_SameNameAsAnExtractedVariableOfAnotherTest_DoesNotMakeTheShortNameAmbiguous()
    {
        // Given
        var store = new VariableStore();
        store.Set("TestA", "id", new JValue("extracted"));
        store.SetLocal("TestB", "id", new JValue("declared"));

        // When
        var result = store.Resolve("id");

        // Then
        result.Value<string>().Should().Be("extracted");
    }

    [Fact]
    public void SetLocal_SameNameTwice_ThrowsTheCollisionError()
    {
        // Given
        var store = new VariableStore();
        store.SetLocal("CreateUser", "email", new JValue("a@example.com"));

        // When
        Action act = () => store.SetLocal("CreateUser", "email", new JValue("b@example.com"));

        // Then
        act.Should().Throw<VariableCollisionException>();
    }

    [Fact]
    public void Resolve_FullPrefixOfUnknownVar_ThrowsTheUndefinedVariableError()
    {
        // Given
        var store = new VariableStore();
        store.SetLocal("CreateUser", "email", new JValue("a@example.com"));

        // When
        Action act = () => store.Resolve("CreateUser", "other");

        // Then
        act.Should().Throw<UndefinedVariableException>();
    }

    #endregion

    [Fact]
    public void Resolve_ShortNameNoTestExtracted_ListsTheKnownNames()
    {
        // Given
        var store = new VariableStore();
        store.Set("CreateUser", "userId", new JValue(7));

        // When
        var act = () => store.Resolve("userID");

        // Then
        act.Should().Throw<UndefinedVariableException>().WithMessage("*userID*Known variables*userId*");
    }
}
