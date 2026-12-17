# Cost management for generative AI workloads (internal note, fictional)

## Token costs
Run cost is driven by input and output tokens. Retrieval that sends only the most relevant passages, short system prompts and response length limits typically cut token spend by 40 percent or more compared with naive prompting.

## Model routing
Use small, inexpensive models for classification, extraction and supervision steps and reserve larger models for complex reasoning or final report writing. Routing by task keeps quality while lowering average cost per request.

## Monitoring and budgets
Track tokens per request, per feature and per business unit. Set budgets and alerts, and report cost per claim alongside quality metrics so that scaling decisions are evidence based.

## Return on investment
Measure ROI as adjuster hours saved, cycle-time reduction and leakage avoided, minus platform, model and change-management costs. Most organisations see payback first in summarisation and intake use cases.
