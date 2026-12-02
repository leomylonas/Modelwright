# Create-only outputs are formatted only when first created

Per spec section 12, a create-only output is written when absent and then belongs to the user: it is never entered in the manifest, hashed, rendered, formatted or deleted. Formatting applies only to the initial content, so a later formatter or version change cannot rewrite code someone now maintains. Protected-region markers in a new create-only file are ordinary text and grant no ownership. Switching an owned output to create-only releases it from the manifest and keeps the file byte for byte.
