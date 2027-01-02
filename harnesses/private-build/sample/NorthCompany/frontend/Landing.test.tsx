import { screen } from "@testing-library/react";
import { expect, it } from "vitest";
import { renderInRouterWithProviders } from "@/test/utils/renderWithProviders";
import Landing from "./Landing";

it("leads to the common sign-in", async () => {
  renderInRouterWithProviders(<Landing />);

  expect(await screen.findByRole("heading", { level: 1, name: "Señales de la costa" })).toBeInTheDocument();
  expect(screen.getByRole("link", { name: "Ingresar" })).toHaveAttribute("href", "/login");
});
