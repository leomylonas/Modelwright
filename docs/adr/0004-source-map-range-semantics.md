# Source ranges are zero-based, UTF-16 and end-exclusive

The source map stores ranges as zero-based line and UTF-16 character positions with an exclusive end, translated from the YAML parser's own positions, including non-ASCII text and CRLF. This matches the Language Server Protocol so a future language server needs no conversion, and it distinguishes an unknown location (no range) from position zero. Diagnostics that are shown to humans add one when printing. Programmatic models have no range.
