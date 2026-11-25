namespace SynapticLens.Api.Tests;

public class WorkspaceManagerTests
{
    #region Non-Public Data Members

    private readonly WorkspaceManager _manager = new();

    #endregion

    #region Non-Public Properties/Methods

    #endregion

    #region Public Interface

    #endregion

    #region Test Methods

    [Fact]
    public void CreateUsesTypeDefaultNameWhenBlank()
    {
        Workspace workspace = _manager.Create(WorkspaceType.Receiver, "   ");
        Assert.Equal("Receiver", workspace.DisplayName);
        Assert.Equal(WorkspaceType.Receiver, workspace.Type);
        Assert.NotEqual(Guid.Empty, workspace.WorkspaceId);
    }

    [Fact]
    public void CreateKeepsProvidedName()
        => Assert.Equal("My Sim", _manager.Create(WorkspaceType.Simulator, "My Sim").DisplayName);

    [Fact]
    public void ListReturnsEveryCreatedWorkspace()
    {
        _manager.Create(WorkspaceType.Simulator, null);
        _manager.Create(WorkspaceType.Analyzer, null);
        Assert.Equal(2, _manager.List().Count);
    }

    [Fact]
    public void RenameUpdatesDisplayName()
    {
        Workspace workspace = _manager.Create(WorkspaceType.Simulator, "old");
        Workspace? renamed = _manager.Rename(workspace.WorkspaceId, "new");
        Assert.Equal("new", renamed?.DisplayName);
        Assert.Equal("new", _manager.List().Single().DisplayName);
    }

    [Fact]
    public void RenameUnknownReturnsNull()
        => Assert.Null(_manager.Rename(Guid.NewGuid(), "x"));

    [Fact]
    public void CloseRemovesWorkspace()
    {
        Workspace workspace = _manager.Create(WorkspaceType.Simulator, null);
        Assert.True(_manager.Close(workspace.WorkspaceId));
        Assert.Empty(_manager.List());
    }

    [Fact]
    public void CloseUnknownReturnsFalse()
        => Assert.False(_manager.Close(Guid.NewGuid()));

    #endregion
}
