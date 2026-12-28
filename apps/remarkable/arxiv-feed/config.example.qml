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
        { name: "Quantum computing",
          query: 'cat:quant-ph AND (abs:"quantum computing" OR abs:"quantum computer" OR abs:qubit OR abs:qubits OR abs:"error correction" OR abs:"quantum algorithm")' },
        { name: "Atomic & optics",
          query: 'cat:physics.atom-ph OR cat:physics.optics OR (cat:quant-ph AND (abs:"quantum optics" OR abs:"cold atoms" OR abs:"atomic magnetometer"))' },
        { name: "Instrumentation",
          query: 'cat:physics.ins-det' },
        { name: "quant-ph (all)",
          query: 'cat:quant-ph' }
    ]
    property int maxResults: 60
}
