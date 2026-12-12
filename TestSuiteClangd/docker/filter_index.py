"""Shrinks a clangd-indexer YAML index to the part the clangd importer can use for the fixture.

The raw index of the fixture is dominated by Qt and the standard library. The converter ignores
symbols outside the source root, except QObject::connect / QObject::disconnect, so this keeps:

- !Symbol documents with a declaration or definition under PREFIX, plus QObject::connect/disconnect;
- !Refs documents for those symbols, reduced to the occurrences located under PREFIX;
- !Relations documents whose subject and object are both kept.

Every kept document is written unchanged, in its original order.

Usage: filter_index.py <index.yaml> <file-uri-prefix>  (writes to stdout)
"""

import sys


def documents(path):
    block = []
    with open(path, encoding="utf-8") as stream:
        for line in stream:
            if line.startswith("--- "):
                if block:
                    yield block
                block = [line]
            elif block:
                block.append(line)
    if block:
        yield block


def value(block, key):
    for line in block:
        if line.startswith(key + ":"):
            return line.split(":", 1)[1].strip().strip("'")
    return None


def under_prefix(lines, quoted_prefix):
    return any("FileURI:" in line and quoted_prefix in line for line in lines)


def main():
    path, prefix = sys.argv[1], sys.argv[2]
    quoted_prefix = "'" + prefix

    kept = set()
    for block in documents(path):
        if block[0].startswith("--- !Symbol"):
            qt_connect = value(block, "Scope") == "QObject::" and value(block, "Name") in ("connect", "disconnect")
            if qt_connect or under_prefix(block, quoted_prefix):
                kept.add(value(block, "ID"))

    out = sys.stdout
    for block in documents(path):
        header = block[0]
        if header.startswith("--- !Symbol"):
            if value(block, "ID") in kept:
                out.writelines(block)
        elif header.startswith("--- !Refs"):
            if value(block, "ID") not in kept:
                continue
            head, items, tail = [], [], []
            for line in block:
                if line.startswith("  - "):
                    items.append([line])
                elif items and line.startswith("    "):
                    items[-1].append(line)
                elif items:
                    tail.append(line)
                else:
                    head.append(line)
            items = [item for item in items if under_prefix(item, quoted_prefix)]
            if items:
                out.writelines(head)
                for item in items:
                    out.writelines(item)
                out.writelines(tail)
        elif header.startswith("--- !Relations"):
            subject = object_ = None
            section = None
            for line in block:
                if line.startswith("Subject:"):
                    section = "subject"
                elif line.startswith("Object:"):
                    section = "object"
                elif line.startswith("  ID:"):
                    if section == "subject":
                        subject = line.split(":", 1)[1].strip().strip("'")
                    elif section == "object":
                        object_ = line.split(":", 1)[1].strip().strip("'")
            if subject in kept and object_ in kept:
                out.writelines(block)


if __name__ == "__main__":
    main()
