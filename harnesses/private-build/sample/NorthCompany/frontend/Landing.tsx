import { useTranslation } from "react-i18next";
import { Link } from "react-router";
import { PublicLanguagePicker } from "@/shared/ui/PublicLanguagePicker";
import "./landing.css";

const texts = {
  es: { title: "Señales de la costa", signIn: "Ingresar" },
  en: { title: "Signals of the coast", signIn: "Sign in" },
};

/// The whole page that a visitor sees at «/»: its own design, the language and the way to the common sign-in.
export default function Landing() {
  const { i18n } = useTranslation();
  const text = i18n.resolvedLanguage === "en" ? texts.en : texts.es;
  return (
    <main className="lighthouse-landing">
      <PublicLanguagePicker />
      <h1>{text.title}</h1>
      <Link to="/login">{text.signIn}</Link>
    </main>
  );
}
