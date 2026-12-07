import {LlmModelEntity} from '../entities/llm-model-entity';

/**
 * Коэффициенты модели относительно дефолтной (она принимается за 1/1).
 * Считаются из цен за 1M токенов, чтобы пользовательские экраны не показывали рубли.
 */
export function withRelativeCoefficients(models: readonly LlmModelEntity[]): LlmModelEntity[] {
  const reference = models.find(model => model.isDefault);
  const inputReference = reference?.inputPriceRubPerMillion;
  const outputReference = reference?.outputPriceRubPerMillion;
  return models.map(model => ({
    ...model,
    relativeInputCoefficient: ratio(model.inputPriceRubPerMillion, inputReference),
    relativeOutputCoefficient: ratio(model.outputPriceRubPerMillion, outputReference),
  }));
}

function ratio(price?: number, reference?: number): number | undefined {
  if (price == null || reference == null || reference <= 0)
    return undefined;
  return price / reference;
}
