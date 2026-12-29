using System.Runtime.CompilerServices;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace Docly.AspNetCore;

/// <summary>Asks the AI that the app already has, through its <see cref="IChatClient"/>.</summary>
internal static class DoclyModel
{
    /// <summary>So that a day can't cost more than expected, on a site that turns Ask AI on and sets no limits.</summary>
    private const int PerDay = 500;

    /// <summary>Gives the options a function that answers, when Ask AI is on and the site has none of its own.</summary>
    public static void Prepare(DoclyAskAiOptions ai, IServiceProvider services, bool on = false)
    {
        if (ai.Enabled == false) ai.Answer = null;
        if (ai.Enabled == false || ai.Answer is not null || !(on || ai.Enabled == true)) return;
        if (services.GetService<IServiceProviderIsService>()?.IsService(typeof(IChatClient)) == false)
            throw new InvalidOperationException("Ask AI is on, but it doesn't know which AI to ask. Register an IChatClient, or give it a function that asks yours.");
        ai.Answer = Ask;
        ai.PerDay ??= PerDay;
    }

    private static async IAsyncEnumerable<string> Ask(DoclyQuestion question, [EnumeratorCancellation] CancellationToken stop)
    {
        var client = question.HttpContext.RequestServices.GetRequiredService<IChatClient>();
        List<ChatMessage> messages = [new(ChatRole.System, question.System), .. question.Messages.Select(m => new ChatMessage(new ChatRole(m.Role), m.Content))];
        await foreach (var piece in client.GetStreamingResponseAsync(messages, cancellationToken: stop))
            yield return piece.Text;
    }
}
