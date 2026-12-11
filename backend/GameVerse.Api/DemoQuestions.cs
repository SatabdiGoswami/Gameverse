using Microsoft.EntityFrameworkCore;

namespace GameVerse.Api;

public static class DemoQuestions
{
    public static async Task Seed(GameDb db)
    {
        if (await db.Categories.AnyAsync() || await db.Questions.AnyAsync())
            throw new InvalidOperationException("Demo import requires an empty question bank; existing content was not changed.");
        var science = new Category { Name = "Science & Space", Description = "From tiny atoms to distant galaxies." };
        var tech = new Category { Name = "Tech & Code", Description = "Put your digital knowledge to the test." };
        var world = new Category { Name = "Around the World", Description = "One planet. A universe of discoveries." };
        var general = new Category { Name = "Brain Mix", Description = "A little of everything. A lot to discover." };
        db.Categories.AddRange(science, tech, world, general);
        void Add(Category category, string text, string a, string b, string c, string d, int correct, string explanation, string difficulty = "Easy")
            => db.Questions.Add(new Question { Category = category, Text = text, Options = [a, b, c, d],
                CorrectIndex = correct, Explanation = explanation, Difficulty = difficulty });
        Add(science, "Which planet has the largest diameter in our solar system?", "Earth", "Saturn", "Jupiter", "Neptune", 2, "Jupiter is the largest planet in our solar system.");
        Add(science, "What is the chemical symbol for gold?", "Ag", "Au", "Fe", "Gd", 1, "Au comes from the Latin word aurum.");
        Add(science, "Which force keeps planets in orbit around the Sun?", "Friction", "Magnetism", "Gravity", "Buoyancy", 2, "Gravity provides the inward acceleration needed for an orbit.");
        Add(science, "What is the SI unit of electrical resistance?", "Volt", "Ampere", "Watt", "Ohm", 3, "Electrical resistance is measured in ohms.", "Medium");
        Add(science, "Which part of a cell contains most of its genetic material?", "Membrane", "Nucleus", "Ribosome", "Cytoplasm", 1, "In eukaryotic cells, most DNA is in the nucleus.", "Medium");
        Add(science, "Which particle carries the electromagnetic force?", "Gluon", "Photon", "Neutrino", "Graviton", 1, "Photons are the gauge bosons of electromagnetism.", "Hard");
        Add(tech, "What does HTTP stand for?", "Hypertext Transfer Protocol", "High Transfer Text Process", "Host Transmission Tool Protocol", "Hyperlink Type Transfer Port", 0, "HTTP is the Hypertext Transfer Protocol.");
        Add(tech, "Which language runs natively in web browsers?", "C#", "JavaScript", "Rust", "SQL", 1, "Browsers include JavaScript engines.");
        Add(tech, "Which Git command copies a remote repository?", "git commit", "git push", "git clone", "git status", 2, "git clone creates a local copy of a repository.");
        Add(tech, "Which HTTP status code means a resource was not found?", "200", "301", "404", "500", 2, "404 means the requested resource was not found.", "Medium");
        Add(tech, "Which SQL keyword combines rows from related tables?", "SORT", "JOIN", "MERGEALL", "APPEND", 1, "JOIN combines rows using a related column or condition.", "Medium");
        Add(tech, "What is binary search's worst-case time complexity on a sorted array?", "O(n)", "O(n squared)", "O(log n)", "O(1)", 2, "Each step halves the remaining search space.", "Hard");
        Add(world, "Which is the largest ocean on Earth?", "Atlantic", "Indian", "Arctic", "Pacific", 3, "The Pacific Ocean is the largest.");
        Add(world, "What is the capital of Japan?", "Seoul", "Tokyo", "Kyoto", "Osaka", 1, "Tokyo is Japan's capital.");
        Add(world, "On which continent is the Sahara Desert?", "Asia", "Africa", "Australia", "South America", 1, "The Sahara spans much of North Africa.");
        Add(world, "Which country has Wellington as its capital?", "Australia", "Canada", "New Zealand", "Ireland", 2, "Wellington is New Zealand's capital.", "Medium");
        Add(world, "Which river flows through Paris?", "Thames", "Danube", "Rhine", "Seine", 3, "The Seine flows through Paris.", "Medium");
        Add(world, "Which strait separates Spain from Morocco?", "Bering Strait", "Strait of Gibraltar", "Strait of Malacca", "Bosporus", 1, "The Strait of Gibraltar connects the Atlantic and Mediterranean.", "Hard");
        Add(general, "How many sides does a hexagon have?", "Five", "Six", "Seven", "Eight", 1, "A hexagon has six sides.");
        Add(general, "Which instrument typically has 88 keys?", "Violin", "Flute", "Piano", "Trumpet", 2, "A standard modern piano has 88 keys.");
        Add(general, "How many players are on a standard football team on the pitch?", "Nine", "Ten", "Eleven", "Twelve", 2, "Association football teams field eleven players including the goalkeeper.");
        Add(general, "What is the next prime number after 7?", "8", "9", "10", "11", 3, "11 is divisible only by 1 and itself.", "Medium");
        Add(general, "Which chess piece moves in an L shape?", "Bishop", "Rook", "Knight", "Queen", 2, "A knight moves two squares along one axis and one along the other.", "Medium");
        Add(general, "What is the sum of the interior angles of a pentagon?", "360 degrees", "450 degrees", "540 degrees", "720 degrees", 2, "The sum is (5 - 2) times 180 = 540 degrees.", "Hard");
        await db.SaveChangesAsync();
        Console.WriteLine("Imported 24 demo questions across 4 categories.");
    }
}
