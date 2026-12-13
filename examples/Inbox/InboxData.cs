// The mailbox: a fixed, generated set of messages (seeded, so every run and every test sees the same inbox). Rows mix day
// headers, one-line messages and messages with a preview of one to four lines, so the list has items of several heights.
namespace InboxExample;

public sealed record Person(string Name, string Email, string Avatar);

public enum SortOrder { Newest, Oldest, Sender }

public sealed class Message
{
    public required int Id { get; init; }
    public required Person From { get; init; }
    public required string Subject { get; init; }
    public required string Body { get; init; }
    public required DateTime Received { get; init; }
    public required string[] Labels { get; init; }
    public string? Photo { get; init; }
    public int Attachments { get; init; }
    public bool Unread { get; set; }
    public bool Starred { get; set; }

    /// <summary>The first sentences of the body, the preview a row shows (empty for short notes).</summary>
    public string Preview => Body.Length <= 60 ? "" : Body[..Math.Min(Body.Length, 320)];
}

/// <summary>One list row: a day header or a message.</summary>
public readonly record struct Row(DateOnly? Day, Message? Message)
{
    public string Key => Day is { } d ? "day-" + d.ToString("yyyy-MM-dd") : "message-" + Message!.Id;
}

public sealed class Mailbox
{
    public const int DefaultCount = 5_000;

    static readonly string[] Names = ["Ada Lovelace", "Grace Hopper", "Alan Turing", "Katherine Johnson", "Linus Pauling",
        "Margaret Hamilton", "Edsger Dijkstra", "Barbara Liskov", "Donald Knuth", "Frances Allen", "Ken Thompson", "Radia Perlman"];
    static readonly string[] Subjects = ["Quarterly report draft", "Lunch on Friday?", "Re: build times", "Photos from the trip",
        "Invoice 2026-114", "Design review notes", "Your package has shipped", "Team offsite agenda", "Re: Re: flaky test",
        "Weekend plans", "New office keys", "Conference talk accepted", "Budget sign-off", "Release checklist", "Hello!"];
    static readonly string[] Sentences = ["Thanks for the quick turnaround on this.", "I have attached the latest version.",
        "Could you take a look before Thursday?", "The numbers in section three still look off to me, and I think we should go over them together.",
        "Let me know what works for you.", "We landed safely and the weather has been wonderful all week.",
        "No rush on this one.", "I moved the meeting to the larger room because more people signed up than we expected.",
        "See you there.", "The release candidate passed every check on the second run, so I think we are good to tag it.",
        "Here is the summary you asked for.", "Ping me if anything is unclear.",
        "On a related note, the coffee machine on the third floor is finally fixed."];
    static readonly string[] AllLabels = ["Work", "Travel", "Finance", "Family", "Urgent"];
    static readonly string[] Photos = ["photos/mountains.png", "photos/dunes.png", "photos/lake.png"];

    readonly List<Message> _messages;
    readonly Dictionary<int, Message> _byId;

    public Mailbox(int count = DefaultCount, int seed = 42)
    {
        var random = new Random(seed);
        var people = Names.Select((n, i) => new Person(n, n.Split(' ')[0].ToLowerInvariant() + "@example.com", $"avatars/a{i + 1:00}.png")).ToArray();
        var time = new DateTime(2026, 12, 13, 18, 0, 0);
        _messages = new(count);
        for (int i = 0; i < count; i++)
        {
            time -= TimeSpan.FromMinutes(random.Next(7, 170));
            int sentences = random.Next(10) switch { < 2 => 0, < 6 => random.Next(1, 3), _ => random.Next(3, 9) };
            var body = sentences == 0 ? "Sounds good." : string.Join(' ', Enumerable.Range(0, sentences).Select(_ => Sentences[random.Next(Sentences.Length)]));
            string[] labels = random.Next(4) == 0 ? new[] { AllLabels[random.Next(AllLabels.Length)] } : random.Next(12) == 0 ? AllLabels[..2] : Array.Empty<string>();
            _messages.Add(new Message
            {
                Id = i + 1,
                From = people[random.Next(people.Length)],
                Subject = Subjects[random.Next(Subjects.Length)] + (random.Next(5) == 0 ? $" ({i % 97})" : ""),
                Body = body,
                Received = time,
                Labels = labels,
                Photo = random.Next(9) == 0 ? Photos[random.Next(Photos.Length)] : null,
                Attachments = random.Next(6) == 0 ? random.Next(1, 4) : 0,
                Unread = i < 40 || random.Next(5) == 0,
                Starred = random.Next(15) == 0,
            });
        }
        _byId = _messages.ToDictionary(m => m.Id);
    }

    public int Count => _messages.Count;
    public IReadOnlyList<Message> All => _messages;
    public Message Get(int id) => _byId[id];
    public int UnreadCount => _messages.Count(m => m.Unread);

    /// <summary>Messages matching the filter, sorted, with a day header before each day's first message (newest and oldest order).</summary>
    public IReadOnlyList<Row> Rows(string query, bool unreadOnly, bool starredOnly, SortOrder order)
    {
        IEnumerable<Message> shown = _messages;
        if (query.Length > 0)
            shown = shown.Where(m => m.Subject.Contains(query, StringComparison.OrdinalIgnoreCase) || m.From.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || m.Body.Contains(query, StringComparison.OrdinalIgnoreCase));
        if (unreadOnly) shown = shown.Where(m => m.Unread);
        if (starredOnly) shown = shown.Where(m => m.Starred);
        shown = order switch
        {
            SortOrder.Oldest => shown.OrderBy(m => m.Received),
            SortOrder.Sender => shown.OrderBy(m => m.From.Name, StringComparer.Ordinal).ThenByDescending(m => m.Received),
            _ => shown,
        };
        var rows = new List<Row>();
        DateOnly? day = null;
        foreach (var m in shown)
        {
            var d = DateOnly.FromDateTime(m.Received);
            if (order != SortOrder.Sender && d != day) { rows.Add(new Row(d, null)); day = d; }
            rows.Add(new Row(null, m));
        }
        return rows;
    }

    public void Delete(int id)
    {
        if (_byId.Remove(id, out var m)) _messages.Remove(m);
    }
}
