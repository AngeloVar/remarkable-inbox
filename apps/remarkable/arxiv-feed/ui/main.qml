// arXiv Feed — AppLoad app for the reMarkable Paper Pro.
// Shows the newest papers for a few saved searches. "Send to reMarkable" drops a tiny
// request file into the GitHub inbox; the repo's Action fetches the PDF and uploads it,
// so the paper lands in the normal reMarkable library (Inbox folder), ready for the pen.
import QtQuick
import "Arxiv.js" as Arxiv

Rectangle {
    id: root
    anchors.fill: parent
    color: "white"

    // AppLoad contract
    signal close
    function unloading() {}

    // ---------------------------------------------------------------- settings
    readonly property string configPath: "file:///home/root/xovi/exthome/appload/arxiv-feed/config.qml"
    property var cfg: configLoader.item
    property bool configured: cfg !== null && cfg !== undefined && cfg.token && cfg.token.length > 10 && cfg.token !== "__TOKEN__"

    Loader {
        id: configLoader
        source: root.configPath
        onStatusChanged: if (status === Loader.Ready) root.reload()
                         else if (status === Loader.Error) root.status = "Couldn't read config.qml — re-run the installer."
    }

    // ---------------------------------------------------------------- state
    readonly property real u: Math.max(0.4, width / 1620)        // 1 unit = 1 px on the full-width Paper Pro screen
    property int feedIndex: 0
    property string status: "Loading…"
    property var selected: null
    property var sentIds: ({})
    property bool busy: false

    ListModel { id: papers }

    function reload() {
        if (!cfg) return;
        var feed = cfg.feeds[feedIndex];
        busy = true;
        status = "Loading " + feed.name + "…";
        papers.clear();
        var xhr = new XMLHttpRequest();
        xhr.onreadystatechange = function() {
            if (xhr.readyState !== XMLHttpRequest.DONE) return;
            busy = false;
            if (xhr.status !== 200) {
                status = "Couldn't reach arXiv (" + (xhr.status || "no connection") + "). Check Wi-Fi, then tap Refresh.";
                return;
            }
            showFeed(xhr.responseText);
        };
        xhr.open("GET", Arxiv.feedUrl(feed.query, cfg.maxResults || 60));
        xhr.send();
    }

    function showFeed(xml) {
        papers.clear();
        var list = Arxiv.parseFeed(xml);
        var now = new Date();
        for (var i = 0; i < list.length; i++) {
            list[i].dayLabel = Arxiv.dayLabel(list[i].day, now);
            papers.append(list[i]);
        }
        status = list.length ? list.length + " papers · newest first" : "No papers found for this search.";
        listView.positionViewAtBeginning();
    }

    function send(p) {
        if (!configured) { sendStatus.text = "No GitHub token set. Re-run the installer."; return; }
        sendStatus.text = "Sending…";
        var xhr = new XMLHttpRequest();
        xhr.onreadystatechange = function() {
            if (xhr.readyState !== XMLHttpRequest.DONE) return;
            if (xhr.status === 201 || xhr.status === 200) {
                var s = Object.assign({}, root.sentIds); s[p.arxivId] = true; root.sentIds = s;
                sendStatus.text = "Sent. It will appear in your Inbox folder in about 2 minutes.";
            } else if (xhr.status === 401) {
                sendStatus.text = "GitHub rejected the token (expired?). Re-run the installer with a new one.";
            } else {
                sendStatus.text = "Couldn't send (" + (xhr.status || "no connection") + "). Try again.";
            }
        };
        xhr.open("PUT", "https://api.github.com/repos/" + cfg.repo + "/contents/" + Arxiv.requestPath(p.arxivId, new Date()));
        xhr.setRequestHeader("Authorization", "Bearer " + cfg.token);
        xhr.setRequestHeader("Accept", "application/vnd.github+json");
        xhr.setRequestHeader("Content-Type", "application/json");
        xhr.send(Arxiv.requestBody(p.arxivId, Qt.btoa(p.arxivId + "\n")));
    }

    // ---------------------------------------------------------------- shared bits
    component Btn: Rectangle {
        id: b
        property string label
        property bool primary: false
        property real u: 1
        signal tapped
        implicitWidth: t.implicitWidth + 56 * u
        implicitHeight: 92 * u
        radius: 12 * u
        color: primary ? "black" : "white"
        border.color: "black"
        border.width: 3 * u
        Text {
            id: t
            anchors.centerIn: parent
            text: b.label
            color: b.primary ? "white" : "black"
            font.pixelSize: 34 * b.u
            font.bold: b.primary
        }
        MouseArea { anchors.fill: parent; onClicked: b.tapped() }
    }

    // ---------------------------------------------------------------- header
    Rectangle {
        id: header
        anchors { left: parent.left; right: parent.right; top: parent.top }
        height: 260 * root.u
        color: "white"

        Text {
            id: appTitle
            anchors { left: parent.left; top: parent.top; leftMargin: 40 * root.u; topMargin: 30 * root.u }
            text: "arXiv Feed"
            font.pixelSize: 56 * root.u
            font.bold: true
        }
        Row {
            anchors { right: parent.right; top: parent.top; rightMargin: 40 * root.u; topMargin: 24 * root.u }
            spacing: 20 * root.u
            Btn { u: root.u; label: root.busy ? "Loading…" : "Refresh"; onTapped: if (!root.busy) root.reload() }
            Btn { u: root.u; label: "Close"; onTapped: root.close() }
        }
        Flickable {
            anchors { left: parent.left; right: parent.right; bottom: parent.bottom; leftMargin: 40 * root.u; bottomMargin: 20 * root.u }
            height: 92 * root.u
            contentWidth: tabs.width
            clip: true
            boundsBehavior: Flickable.StopAtBounds
            Row {
                id: tabs
                spacing: 16 * root.u
                Repeater {
                    model: root.cfg ? root.cfg.feeds : []
                    Btn {
                        u: root.u
                        label: modelData.name
                        primary: index === root.feedIndex
                        onTapped: { root.feedIndex = index; root.selected = null; root.reload() }
                    }
                }
            }
        }
        Rectangle { anchors { left: parent.left; right: parent.right; bottom: parent.bottom } height: 3 * root.u; color: "black" }
    }

    Text {
        id: statusLine
        anchors { left: parent.left; right: parent.right; top: header.bottom; margins: 40 * root.u; topMargin: 16 * root.u }
        text: root.configured || !root.cfg ? root.status
              : root.status + "   (Send is off: no GitHub token in config.qml)"
        font.pixelSize: 28 * root.u
        color: "#444444"
        elide: Text.ElideRight
    }

    // ---------------------------------------------------------------- list
    ListView {
        id: listView
        visible: root.selected === null
        anchors { left: parent.left; right: parent.right; top: statusLine.bottom; bottom: parent.bottom; topMargin: 12 * root.u }
        clip: true
        model: papers
        boundsBehavior: Flickable.StopAtBounds
        flickDeceleration: 6000          // stops quickly: e-ink can't show smooth scrolling anyway

        section.property: "dayLabel"
        section.delegate: Rectangle {
            width: listView.width
            height: 72 * root.u
            color: "#e8e8e8"
            Text {
                anchors { left: parent.left; leftMargin: 40 * root.u; verticalCenter: parent.verticalCenter }
                text: section
                font.pixelSize: 30 * root.u
                font.bold: true
            }
        }

        delegate: Rectangle {
            width: listView.width
            height: col.height + 48 * root.u
            color: "white"
            Column {
                id: col
                anchors { left: parent.left; right: parent.right; top: parent.top; margins: 40 * root.u; topMargin: 24 * root.u }
                spacing: 8 * root.u
                Text {
                    width: parent.width
                    text: (root.sentIds[model.arxivId] ? "[sent] " : "") + model.title
                    font.pixelSize: 36 * root.u
                    font.bold: true
                    wrapMode: Text.WordWrap
                    maximumLineCount: 3
                    elide: Text.ElideRight
                }
                Text {
                    width: parent.width
                    text: model.authors + "   ·   " + model.arxivId
                    font.pixelSize: 28 * root.u
                    color: "#333333"
                    elide: Text.ElideRight
                }
            }
            Rectangle { anchors { left: parent.left; right: parent.right; bottom: parent.bottom; leftMargin: 40 * root.u; rightMargin: 40 * root.u } height: 1; color: "#999999" }
            MouseArea {
                anchors.fill: parent
                onClicked: { sendStatus.text = ""; var r = papers.get(index); root.selected = { arxivId: r.arxivId, title: r.title, authors: r.authors, summary: r.summary, day: r.day, categories: r.categories } }
            }
        }
    }

    // ---------------------------------------------------------------- detail
    Item {
        id: detail
        visible: root.selected !== null
        anchors { left: parent.left; right: parent.right; top: statusLine.bottom; bottom: parent.bottom; topMargin: 12 * root.u }

        Row {
            id: actions
            anchors { left: parent.left; right: parent.right; bottom: parent.bottom; margins: 40 * root.u }
            spacing: 24 * root.u
            Btn { u: root.u; label: "Back"; onTapped: root.selected = null }
            Btn {
                u: root.u
                label: root.selected && root.sentIds[root.selected.arxivId] ? "Sent" : "Send to reMarkable"
                primary: true
                onTapped: if (root.selected) root.send(root.selected)
            }
        }
        Text {
            id: sendStatus
            anchors { left: parent.left; right: parent.right; bottom: actions.top; margins: 40 * root.u; bottomMargin: 16 * root.u }
            font.pixelSize: 30 * root.u
            wrapMode: Text.WordWrap
        }

        Flickable {
            anchors { left: parent.left; right: parent.right; top: parent.top; bottom: sendStatus.top; margins: 40 * root.u; topMargin: 8 * root.u }
            contentHeight: info.height
            clip: true
            boundsBehavior: Flickable.StopAtBounds
            flickDeceleration: 6000
            Column {
                id: info
                width: parent.width
                spacing: 20 * root.u
                Text {
                    width: parent.width
                    text: root.selected ? root.selected.title : ""
                    font.pixelSize: 46 * root.u
                    font.bold: true
                    wrapMode: Text.WordWrap
                }
                Text {
                    width: parent.width
                    text: root.selected ? root.selected.authors : ""
                    font.pixelSize: 32 * root.u
                    wrapMode: Text.WordWrap
                }
                Text {
                    width: parent.width
                    text: root.selected ? "arXiv:" + root.selected.arxivId + "   ·   " + root.selected.day + "   ·   " + root.selected.categories : ""
                    font.pixelSize: 28 * root.u
                    color: "#444444"
                    wrapMode: Text.WordWrap
                }
                Rectangle { width: parent.width; height: 2 * root.u; color: "black" }
                Text {
                    width: parent.width
                    text: root.selected ? root.selected.summary : ""
                    font.pixelSize: 34 * root.u
                    lineHeight: 1.25
                    wrapMode: Text.WordWrap
                }
            }
        }
    }
}
