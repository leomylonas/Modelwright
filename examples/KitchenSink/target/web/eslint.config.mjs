// Optional second formatter: applies only fixable rules, after Prettier. See ../../README.md.
import tseslint from "typescript-eslint";

export default tseslint.config({
  files: ["src/**/*.{ts,tsx}"],
  languageOptions: { parser: tseslint.parser },
  rules: {
    "prefer-const": "error",
    "no-var": "error",
  },
});
