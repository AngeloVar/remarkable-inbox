.pragma library
// Plain helpers, kept out of the QML so they can be tested on a PC.

function decode(s) {
    return s.replace(/&lt;/g, "<").replace(/&gt;/g, ">").replace(/&quot;/g, "\"")
            .replace(/&#39;/g, "'").replace(/&apos;/g, "'").replace(/&amp;/g, "&");
}

function clean(s) {
    return decode(s).replace(/\s+/g, " ").trim();
}

function tag(xml, name) {
    var m = new RegExp("<" + name + "[^>]*>([\\s\\S]*?)</" + name + ">").exec(xml);
    return m ? m[1] : "";
}

// Parses an arXiv API Atom response into a list of plain objects.
function parseFeed(xml) {
    var out = [];
    var parts = xml.split("<entry>");
    for (var i = 1; i < parts.length; i++) {
        var e = parts[i].split("</entry>")[0];
        var idUrl = clean(tag(e, "id"));                       // http://arxiv.org/abs/2401.01234v1
        var m = /arxiv\.org\/abs\/(.+?)(v\d+)?$/.exec(idUrl);
        if (!m) continue;
        var authors = [];
        var re = /<author>[\s\S]*?<name>([\s\S]*?)<\/name>[\s\S]*?<\/author>/g, a;
        while ((a = re.exec(e)) !== null) authors.push(clean(a[1]));
        var cats = [];
        var rc = /<category[^>]*term="([^"]+)"/g, c;
        while ((c = rc.exec(e)) !== null) cats.push(c[1]);
        var published = clean(tag(e, "published"));
        out.push({
            arxivId: m[1],
            title: clean(tag(e, "title")),
            summary: clean(tag(e, "summary")),
            authors: authors.length > 4 ? authors.slice(0, 3).join(", ") + " et al." : authors.join(", "),
            published: published,
            day: published.substring(0, 10),
            categories: cats.join("  ")
        });
    }
    return out;
}

function feedUrl(query, max) {
    return "https://export.arxiv.org/api/query?search_query=" + encodeURIComponent(query)
         + "&sortBy=submittedDate&sortOrder=descending&max_results=" + (max || 60);
}

// "2026-12-28" → "Today" / "Yesterday" / "Mon 22 Dec"
function dayLabel(day, now) {
    var d = new Date(day + "T00:00:00Z");
    var t = new Date(Date.UTC(now.getUTCFullYear(), now.getUTCMonth(), now.getUTCDate()));
    var diff = Math.round((t - d) / 86400000);
    if (diff <= 0) return "Today";
    if (diff === 1) return "Yesterday";
    var days = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];
    var months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec"];
    return days[d.getUTCDay()] + " " + d.getUTCDate() + " " + months[d.getUTCMonth()];
}

// Body for GitHub's "create file" API: a one-line request file the inbox Action turns into the PDF.
function requestBody(arxivId, b64) {
    return JSON.stringify({ message: "Request arXiv " + arxivId, content: b64 });
}

function requestPath(arxivId, now) {
    return "inbox/" + arxivId.replace(/\//g, "_") + "-" + now.getTime() + ".arxiv";
}
