// arXiv Feed settings. The installer writes this file as config.qml next to the app.
// Edit feeds freely: "query" uses arXiv's search syntax (cat:, abs:, ti:, au:, AND, OR, ANDNOT).
import QtQuick

QtObject {
    // Fine-grained GitHub token with Contents: Read and write on the inbox repo
    property string token: "__TOKEN__"
    property string repo: "AngeloVar/remarkable-inbox"

    property var feeds: [
        { name: "NV & sensing",
          query: '(cat:quant-ph OR cat:cond-mat.mes-hall OR cat:physics.app-ph OR cat:physics.ins-det) AND (abs:"nitrogen-vacancy" OR abs:"NV center" OR abs:"NV centers" OR abs:"quantum sensing" OR abs:ODMR OR abs:"diamond magnetometry")' },
        { name: "Magnetometry",
          query: '(cat:quant-ph OR cat:physics.ins-det OR cat:physics.atom-ph) AND (abs:magnetometer OR abs:magnetometry)' },
        { name: "quant-ph (all)",
          query: 'cat:quant-ph' }
    ]
    property int maxResults: 60
}
