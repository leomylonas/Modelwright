# Models are YAML only

Models are loaded from YAML documents and nothing else (one document per file, no anchors, aliases, merge keys or tags). Supporting JSON or other formats would multiply the source-mapping, schema-parity and strictness work for no 0.1.0 benefit, while YAML is readable for agents and humans and keeps every document attributable to a file and range. A second format would need its own source map and its own agreement with the exported schema.
