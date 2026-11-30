# Fitted score models

Put one `*.json` per strategy here, produced by `research/tools/fit_score_model.py` from **recorded Observed** data.
The API loads and validates them at startup; an invalid file stops startup. With no file, a strategy is **UNCALIBRATED**:
its candidates have no score and are not eligible for paper trading. No model ships with the repository, because no
validated model exists yet.
