namespace ContextGuru;

/// <summary>Searches the current project's handoffs in the terminal, printing metadata only.</summary>
public static class ContextSearcher
{
    public static Task<int> RunAsync(TextWriter output, TextWriter error, string query) =>
        ContextLister.RunListLikeAsync(output, error, operations => operations.SearchAsync(query));
}
