# SPDX-License-Identifier: GPL-3.0-only
"""Read notes, or edit an isolated copy of a binary PowerPoint file."""
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(sys.executable))
import uno
from com.sun.star.beans import PropertyValue
from com.sun.star.connection import NoConnectException


def prop(name, value):
    return PropertyValue(name, 0, value, 0)


def connect(pipe):
    local = uno.getComponentContext()
    resolver = local.ServiceManager.createInstanceWithContext(
        "com.sun.star.bridge.UnoUrlResolver", local)
    for _ in range(200):
        try:
            ctx = resolver.resolve("uno:pipe,name=" + pipe + ";urp;StarOffice.ComponentContext")
            return ctx.ServiceManager.createInstanceWithContext("com.sun.star.frame.Desktop", ctx)
        except NoConnectException:
            time.sleep(.1)
    raise TimeoutError()


def open_deck(desktop, path, writable=False):
    options = (prop("Hidden", True), prop("ReadOnly", not writable),
               prop("MacroExecutionMode", 0), prop("UpdateDocMode", 0),
               prop("Silent", True), prop("AsTemplate", False))
    doc = desktop.loadComponentFromURL(uno.systemPathToFileUrl(path), "_blank", 0, options)
    if not doc or not doc.supportsService("com.sun.star.presentation.PresentationDocument"):
        raise ValueError("Not a presentation")
    return doc


def entries(doc):
    pages = doc.getDrawPages()
    if not 0 < pages.Count <= 500:
        raise ValueError("Slide count")
    for i in range(pages.Count):
        notes = pages.getByIndex(i).getNotesPage()
        shapes = [notes.getByIndex(j) for j in range(notes.Count)]
        bodies = [s for s in shapes if s.ShapeType == "com.sun.star.presentation.NotesShape"]
        if len(bodies) != 1:
            raise ValueError("Ambiguous notes")
        yield bodies[0]


def read_notes(doc):
    result = []
    for shape in entries(doc):
        text = "" if shape.IsEmptyPresentationObject else shape.String
        result.append(text.replace("\r\n", "\n").replace("\r", "\n"))
    if sum(map(len, result)) > 4000000:
        raise ValueError("Notes too long")
    return result


def public_text(doc):
    # Read only drawing pages. Notes and master placeholders are private to the operator.
    def lines(group):
        for i in range(group.Count):
            shape = group.getByIndex(i)
            if shape.supportsService("com.sun.star.drawing.GroupShape"):
                yield from lines(shape)
            elif not getattr(shape, "IsEmptyPresentationObject", False):
                text = (getattr(shape, "String", "") or "").strip()
                if text:
                    yield text

    pages = doc.getDrawPages()
    if not 0 < pages.Count <= 500:
        raise ValueError("Slide count")
    result = ["\n".join(lines(pages.getByIndex(i))) for i in range(pages.Count)]
    if sum(map(len, result)) > 1000000:
        raise ValueError("Slides too long")
    return result


def slide_content(doc):
    # A binary save rewrites the document. Reject any change in slide count,
    # visible text, shape order, page dimensions or slide visibility.
    def shape_content(shape):
        if shape.supportsService("com.sun.star.drawing.GroupShape"):
            return tuple(shape_content(shape.getByIndex(i)) for i in range(shape.Count))
        # Impress can map a subtitle placeholder to a custom shape in PPT.
        return getattr(shape, "String", None)
    pages = doc.getDrawPages()
    result = []
    for i in range(pages.Count):
        page = pages.getByIndex(i)
        result.append((page.Width, page.Height, page.Visible,
                       tuple(shape_content(page.getByIndex(j)) for j in range(page.Count))))
    return result


def run(request):
    desktop = connect(request["pipe"])
    path = request["path"]
    edit = request["index"] >= 0
    doc = open_deck(desktop, path, edit)
    try:
        if request.get("output"):
            options = dict(ExportHiddenSlides=True, UseLosslessCompression=True,
                           ReduceImageResolution=False, ExportNotesPages=False,
                           ExportOnlyNotesPages=False)
            export = prop("FilterData", None)
            export.Value = uno.Any("[]com.sun.star.beans.PropertyValue",
                                   tuple(prop(k, v) for k, v in options.items()))
            doc.storeToURL(uno.systemPathToFileUrl(request["output"]),
                           (prop("FilterName", "impress_pdf_Export"), export))
            if not path.lower().endswith(".ppt"):
                return []
            try:
                return read_notes(doc)
            except Exception:
                # Broken notes do not prevent rendering the public slides.
                return []
        if request.get("slideText") and not edit:
            return public_text(doc)
        if not edit:
            return read_notes(doc)
        if doc.isReadonly() or not path.lower().endswith(".ppt"):
            raise ValueError("Not writable")
        before = slide_content(doc)
        index = request["index"]
        note = list(entries(doc))[index]
        note.String = request["text"]
        doc.store()
    finally:
        doc.close(True)
    saved = open_deck(desktop, path)
    try:
        if before != slide_content(saved):
            raise ValueError("Slides changed")
        return read_notes(saved)
    finally:
        saved.close(True)


if __name__ == "__main__":
    data = json.loads(sys.stdin.buffer.read().decode("utf-8-sig"))
    print(json.dumps(run(data), ensure_ascii=True))
