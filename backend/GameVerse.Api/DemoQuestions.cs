using Microsoft.EntityFrameworkCore;

namespace GameVerse.Api;

public static class DemoQuestions
{
    public static async Task Seed(GameDb db)
    {
        if (await db.Categories.AnyAsync() || await db.Questions.AnyAsync())
            throw new InvalidOperationException("Demo import requires an empty question bank; existing content was not changed.");
        db.Questions.AddRange(CreateQuestions());
        await db.SaveChangesAsync();
        Console.WriteLine("Imported 24 demo questions across 4 categories.");
    }

    // Older banks and room snapshots predate the hint field. Match the full question,
    // not its database ID, so edited or custom questions never receive an unrelated clue.
    public static string? FindHint(QuestionSnapshot question) => CreateQuestions()
        .FirstOrDefault(x => x.Text == question.Text && x.CorrectIndex == question.CorrectIndex &&
            x.Options.SequenceEqual(question.Options))?.Hint;

    private static List<Question> CreateQuestions()
    {
        var questions = new List<Question>();
        var science = new Category { Name = "Science & Space", Description = "From tiny atoms to distant galaxies." };
        var tech = new Category { Name = "Tech & Code", Description = "Put your digital knowledge to the test." };
        var world = new Category { Name = "Around the World", Description = "One planet. A universe of discoveries." };
        var general = new Category { Name = "Brain Mix", Description = "A little of everything. A lot to discover." };
        void Add(Category category, string text, string a, string b, string c, string d, int correct, string explanation, string hint, string difficulty = "Easy")
            => questions.Add(new Question { Category = category, Text = text, Options = [a, b, c, d],
                CorrectIndex = correct, Explanation = explanation, Hint = hint, Difficulty = difficulty });
        Add(science, "Which planet has the largest diameter in our solar system?", "Earth", "Saturn", "Jupiter", "Neptune", 2, "Jupiter is the largest planet in our solar system.", "Think of the gas giant famous for its Great Red Spot.");
        Add(science, "What is the chemical symbol for gold?", "Ag", "Au", "Fe", "Gd", 1, "Au comes from the Latin word aurum.", "Its symbol comes from a Latin name, rather than the English name of the metal.");
        Add(science, "Which force keeps planets in orbit around the Sun?", "Friction", "Magnetism", "Gravity", "Buoyancy", 2, "Gravity provides the inward acceleration needed for an orbit.", "Think of the attraction between objects with mass, even across empty space.");
        Add(science, "What is the SI unit of electrical resistance?", "Volt", "Ampere", "Watt", "Ohm", 3, "Electrical resistance is measured in ohms.", "Divide potential difference by electric current; the resulting unit uses the Greek letter omega.", "Medium");
        Add(science, "Which part of a cell contains most of its genetic material?", "Membrane", "Nucleus", "Ribosome", "Cytoplasm", 1, "In eukaryotic cells, most DNA is in the nucleus.", "Look for the membrane-enclosed compartment that houses chromosomes.", "Medium");
        Add(science, "Which particle carries the electromagnetic force?", "Gluon", "Photon", "Neutrino", "Graviton", 1, "Photons are the gauge bosons of electromagnetism.", "The same particle is a quantum of light.", "Hard");
        Add(tech, "What does HTTP stand for?", "Hypertext Transfer Protocol", "High Transfer Text Process", "Host Transmission Tool Protocol", "Hyperlink Type Transfer Port", 0, "HTTP is the Hypertext Transfer Protocol.", "Think of a set of communication rules for exchanging linked documents on the web.");
        Add(tech, "Which language runs natively in web browsers?", "C#", "JavaScript", "Rust", "SQL", 1, "Browsers include JavaScript engines.", "This scripting language adds interactivity to pages built with HTML and CSS.");
        Add(tech, "Which Git command copies a remote repository?", "git commit", "git push", "git clone", "git status", 2, "git clone creates a local copy of a repository.", "You need a local copy with the project's history, not a command that uploads or saves changes.");
        Add(tech, "Which HTTP status code means a resource was not found?", "200", "301", "404", "500", 2, "404 means the requested resource was not found.", "Look in the client-error family, rather than success, redirects, or server errors.", "Medium");
        Add(tech, "Which SQL keyword combines rows from related tables?", "SORT", "JOIN", "MERGEALL", "APPEND", 1, "JOIN combines rows using a related column or condition.", "Think of matching records through a shared key, rather than ordering them.", "Medium");
        Add(tech, "What is binary search's worst-case time complexity on a sorted array?", "O(n)", "O(n squared)", "O(log n)", "O(1)", 2, "Each step halves the remaining search space.", "Each comparison halves the search space; doubling the input adds roughly one comparison.", "Hard");
        Add(world, "Which is the largest ocean on Earth?", "Atlantic", "Indian", "Arctic", "Pacific", 3, "The Pacific Ocean is the largest.", "Look for the ocean between the Americas and eastern Asia, bordered by the Ring of Fire.");
        Add(world, "What is the capital of Japan?", "Seoul", "Tokyo", "Kyoto", "Osaka", 1, "Tokyo is Japan's capital.", "This city was once called Edo.");
        Add(world, "On which continent is the Sahara Desert?", "Asia", "Africa", "Australia", "South America", 1, "The Sahara spans much of North Africa.", "The desert stretches across countries including Algeria, Libya, and Egypt.");
        Add(world, "Which country has Wellington as its capital?", "Australia", "Canada", "New Zealand", "Ireland", 2, "Wellington is New Zealand's capital.", "Think of the island nation whose two main islands are separated by Cook Strait.", "Medium");
        Add(world, "Which river flows through Paris?", "Thames", "Danube", "Rhine", "Seine", 3, "The Seine flows through Paris.", "Notre-Dame stands on an island in this river, which flows into the English Channel.", "Medium");
        Add(world, "Which strait separates Spain from Morocco?", "Bering Strait", "Strait of Gibraltar", "Strait of Malacca", "Bosporus", 1, "The Strait of Gibraltar connects the Atlantic and Mediterranean.", "Look for the narrow gateway between the Atlantic Ocean and the Mediterranean Sea.", "Hard");
        Add(general, "How many sides does a hexagon have?", "Five", "Six", "Seven", "Eight", 1, "A hexagon has six sides.", "Picture a honeycomb cell and count the edges around it.");
        Add(general, "Which instrument typically has 88 keys?", "Violin", "Flute", "Piano", "Trumpet", 2, "A standard modern piano has 88 keys.", "Its black and white keys operate hammers that strike strings.");
        Add(general, "How many players are on a standard football team on the pitch?", "Nine", "Ten", "Eleven", "Twelve", 2, "Association football teams field eleven players including the goalkeeper.", "Add the goalkeeper to a full set of ten outfield players.");
        Add(general, "What is the next prime number after 7?", "8", "9", "10", "11", 3, "11 is divisible only by 1 and itself.", "Skip even candidates and multiples of three; a prime has no divisors other than itself and one.", "Medium");
        Add(general, "Which chess piece moves in an L shape?", "Bishop", "Rook", "Knight", "Queen", 2, "A knight moves two squares along one axis and one along the other.", "This piece can jump over other pieces.", "Medium");
        Add(general, "What is the sum of the interior angles of a pentagon?", "360 degrees", "450 degrees", "540 degrees", "720 degrees", 2, "The sum is (5 - 2) times 180 = 540 degrees.", "Draw diagonals from one vertex to split the shape into triangles, then add their angle totals.", "Hard");
        return questions;
    }
}
