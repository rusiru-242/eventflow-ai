These are SYNTHETIC fixtures: the events and equipment are invented and the model outputs were written by hand to look
like a model's JSON. None was recorded from Gemini. Each file holds the run input the API would send (`run`), the answers
a scripted model gives in turn (`model_outputs`, objects or raw text) and what the test expects (`expect`). The timeout
case is a test in `test_resource_agent.py` (a slow model), not a file.
